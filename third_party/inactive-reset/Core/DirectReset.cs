using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace InactiveReset.Core;

public sealed record DirectResetResult(Vec3 Target, Vec3 Observed, double PauseMilliseconds,
    RollingMotionResult? Motion)
{
    /// <summary>Active Reset patch 47: how long each part took, for the Copy log.</summary>
    public string Timing { get; init; } = "";
}

/// <summary>Active Reset patch 5: extra state written in the same physics pause as the pose (prepare and apply run while
/// paused; Apply must not throw for its own items).</summary>
public interface IDirectResetExtension
{
    void Prepare();
    void Apply(Action boundary);
    void VerifyApplied();
    /// <summary>Active Reset patch 47: asked after Prepare, before anything is written: something did not match LMU's telemetry at
    /// this moment and may match in a fresh frame.</summary>
    bool WantsAnotherFrame => false;
}

/// <summary>Active Reset patch 47: nothing was written: end this pause and prepare again on a fresh frame.</summary>
internal sealed class FreshFrameNeeded(string message) : GateException(message);

public static class DirectReset
{
    internal static void RequireCoherentObservation(Vec3 target,double initialSpeedKmh,TelemetrySnapshot sample,double elapsed)
    {
        var speed=sample.SpeedKmh;
        if(!target.IsFinite||!sample.Pose.Position.IsFinite||speed is null||!double.IsFinite(speed.Value)||
            !double.IsFinite(initialSpeedKmh)||initialSpeedKmh<0||!double.IsFinite(elapsed)||elapsed<=0)
            throw new GateException("Direct reset produced invalid resumed telemetry.");
        var p=sample.Pose.Position;
        var distance=Math.Sqrt(Math.Pow((double)p.X-target.X,2)+Math.Pow((double)p.Y-target.Y,2)+Math.Pow((double)p.Z-target.Z,2));
        // Allow normal acceleration and travel at any speed, but detect a jump or automatic pit recovery.
        var travel=5+elapsed*(Math.Max(initialSpeedKmh,speed.Value)/3.6+10);
        if(distance>travel)throw new GateException("Direct reset became unstable after resume; the car left the expected travel area.");
    }

    internal static void RequireDriver(JsonObject state)
    {
        if(state["MultiStintState"]?.GetValue<string>() != "DRIVING" ||
            state["playerVehicleLoaded"]?.GetValue<bool>() != true ||
            state["inControlOfVehicle"]?.GetValue<bool>() != true ||
            state["inMonitor"]?.GetValue<bool>() != false ||
            state["isReplayActive"]?.GetValue<bool>() != false ||
            string.IsNullOrWhiteSpace(state["PitState"]?.GetValue<string>()))
            throw new GateException("Direct reset requires active driving control outside the garage.");
    }

    internal static void RequireReleasedControls(TelemetrySnapshot sample)
    {
        var inputs = sample.Details?.Values;
        if (inputs is null)
            throw new GateException("Driver input telemetry is unavailable. On-track reset refused.");
        foreach (var (field, label, tolerance) in new[]
        {
            ("mUnfilteredThrottle", "Release the throttle", 0.01),
            ("mUnfilteredBrake", "Release the brake", 0.01),
            ("mUnfilteredClutch", "Release the clutch", 0.01),
            ("mUnfilteredSteering", "Centre the steering wheel", 0.02),
        })
        {
            if (!inputs.TryGetValue(field, out var reading) || reading is not { } value || !double.IsFinite(value))
                throw new GateException("Driver input telemetry is unavailable. On-track reset refused.");
            if (Math.Abs(value) > tolerance)
                throw new GateException($"{label} and retry the teleport.");
        }
    }

    // Discard the teleported partial lap; the next line crossing starts a timed lap.
    internal static Dictionary<string, byte[]> LapRepair() => new()
    {
        ["pitState"] = BitConverter.GetBytes(0), ["pitFlag"] = [0],
        ["sector"] = BitConverter.GetBytes(LapValidityController.LastSector),
        ["countLapFlag"] = BitConverter.GetBytes((int)LapCounting.LapOnly), ["lapCountsNext"] = [1],
    };

    public static DirectResetResult Restore(GameSession game,Checkpoint checkpoint,string offsets,
        LmuSessionClient menu,bool restoreSpeed,Action<string> progress,CancellationToken cancellation,IDirectResetExtension? extension=null,
        bool requireReleasedControls=true,Action? beforeResume=null)
    {
        // Active Reset patch 8: the released-pedals / centred-wheel rule is optional. Physics is paused while the pose is
        // written, so the inputs cannot change anything then; after the resume they simply act on the restored car.
        void Released(TelemetrySnapshot sample){if(requireReleasedControls)RequireReleasedControls(sample);}
        var layout=game.RequireMotion();
        menu.RequirePracticeAsync(cancellation).GetAwaiter().GetResult();
        RequireDriver(menu.GameStateAsync(cancellation).GetAwaiter().GetResult());
        using var sdk=new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(offsets,"shared-memory.json")));
        var live=new LiveStateReader(game);var slot=live.ResolveSlotIndex();
        if(slot is <0 or >=104)throw new GateException("Invalid direct-reset player slot.");
        var vehicle=game.Offsets.Containers.ContainerAddress(game.ModuleBase,slot)+game.Offsets.Containers.VehicleDelta;
        var physics=game.Memory.ReadUInt64(vehicle+layout.VehiclePhysics);
        bool Same()=>!game.Process.HasExited&&live.ResolveSlotIndex()==slot&&live.ReadControlOwner(slot)==0&&
            physics!=0&&game.Memory.ReadUInt64(vehicle+layout.VehiclePhysics)==physics;
        TelemetrySnapshot Read(bool boundary=false){cancellation.ThrowIfCancellationRequested();if(!Same())throw new GateException("Direct-reset session changed.");
            var s=(boundary?sdk.ReadBoundary():sdk.Read())??throw new GateException("No player telemetry.");
            new SessionIdentity(s.TrackName,s.VehicleName).RequireMatches(checkpoint);
            if(restoreSpeed)RollingMotion.RequireIdentity(checkpoint,s);return s;}
        var total=Stopwatch.StartNew();
        var first=Read();
        Released(first);
        layout.ReadEngineSetter(game,game.Memory.ReadUInt64(physics+layout.PhysicsEngine));
        if(restoreSpeed)RollingMotion.RequireEligible(checkpoint,true,new(first.TrackName,first.VehicleName));
        // Active Reset patch 47: wait only until LMU's clock moves (a fixed 50 ms before)
        void WaitForNewFrame(double after)
        {
            var wait=Stopwatch.StartNew();
            while(Read(boundary:true).ElapsedTime<=after){
                if(wait.ElapsedMilliseconds>=100)throw new GateException("Resume the game before direct reset.");
                Thread.Sleep(2);
            }
        }
        WaitForNewFrame(first.ElapsedTime);
        using var hold=restoreSpeed?RollingBrakeHold.Prepare(menu,Same,progress,cancellation,onTrack:true):null;
        var pause=PhysicsPause.Prepare(game,Same);
        var lapRepair=LapRepair();
        ulong LapAddress(string field)=>game.Offsets.Containers.FieldAddress(game.ModuleBase,slot,field);
        foreach(var (field,bytes) in lapRepair)game.Memory.RequireWritableDataPage(LapAddress(field),bytes.Length);
        DirectPosePlan? pose=null;GearMotionPlan? gears=null;double frozen=0;var duration=Stopwatch.StartNew();
        double before=total.Elapsed.TotalMilliseconds,prepared=0,written=0,verified=0;var tries=1;var standstill=new Stopwatch();
        void Boundary(){cancellation.ThrowIfCancellationRequested();if(!pause.IsPaused||Read(boundary:true).ElapsedTime!=frozen)throw new GateException("Direct-reset pause boundary changed.");}
        void Paused(JsonObject state){RequireDriver(state);Boundary();}
        progress(requireReleasedControls?"Resetting to checkpoint. Keep the pedals released and the wheel centred until driving resumes.":"Resetting to checkpoint.");
        Released(Read());
        try{
            // Active Reset patch 47: up to two more tries on a fresh frame, only while nothing has been written: ApplyWhilePaused
            // lets go of the pause when the preparation stops, and everything is read and planned again.
            for(;;tries++)try{
            standstill.Restart();
            RollingMotion.ApplyWhilePaused(pause,()=>{
                var stateTask=menu.GameStateAsync(cancellation);
                Thread.Sleep(25);
                var pausedSample=Read();
                frozen=pausedSample.ElapsedTime;
                Released(pausedSample);
                pose=DirectPosePlan.Prepare(game,slot,checkpoint.Pose,restoreSpeed?checkpoint.LocalVelocityMetresPerSecond:null);
                gears=GearMotionPlan.PrepareForReset(game,slot,pose,restoreSpeed?checkpoint.Gear:0);
                Paused(stateTask.GetAwaiter().GetResult());
                string State()=>JsonSerializer.Serialize(new{body=pose.ReadState(),gear=gears.ReadState()});
                var settled=State();Thread.Sleep(25);Boundary();
                if(settled!=State())throw new FreshFrameNeeded("Direct-reset state is not stable while paused.");
                pose.Preflight();gears.Preflight();
                extension?.Prepare();Boundary();
                if(tries<3&&extension?.WantsAnotherFrame==true)throw new FreshFrameNeeded("The car state did not match LMU's telemetry yet.");
                Released(Read());
                prepared=standstill.Elapsed.TotalMilliseconds;
            },()=>{pose!.Apply(Boundary);gears!.Apply(Boundary);extension?.Apply(Boundary);
                foreach(var (field,bytes) in lapRepair){Boundary();game.Memory.WriteVerified(LapAddress(field),bytes);}
                written=standstill.Elapsed.TotalMilliseconds;
            },()=>{
                var stateTask=menu.GameStateAsync(cancellation);
                Boundary();pose!.VerifyApplied();gears!.VerifyApplied();extension?.VerifyApplied();
                foreach(var (field,bytes) in lapRepair)
                    if(!game.Memory.ReadBytes(LapAddress(field),bytes.Length).SequenceEqual(bytes))
                        throw new GateException($"Direct-reset lap repair did not verify: {field}.");
                Paused(stateTask.GetAwaiter().GetResult());
                verified=standstill.Elapsed.TotalMilliseconds;
                // Active Reset patch 49: everything is written and checked; the app's pause before the driving goes on.
                // It never throws and may have ended the pause itself (the dispose of this one then finds nothing to do).
                beforeResume?.Invoke();
            });
            break;
            }catch(FreshFrameNeeded) when(tries<3){
                if(pause.IsPaused)throw;                 // not expected: the pause is let go before this
                pause=PhysicsPause.Prepare(game,Same);
                WaitForNewFrame(frozen);
            }
        }catch(Exception ex){bool paused;try{paused=pause.IsPaused;}catch{paused=false;}
            throw new GateException((paused?"Direct reset failed; physics remains paused after a possible partial update. Restart LMU before another reset. ":"Direct reset failed. ")+ex.Message);}
        // Active Reset patch 12: LMU's Hold Brakes stays released until the 2 s check below is done (the using disposes it),
        // so a car restored from standstill in the pits is not braked by the hold while it drives off.
        duration.Stop();
        var timing=FormattableString.Invariant($"LMU's physics stood still for {verified:0} ms (preparing {prepared:0} ms, writing {written-prepared:0} ms, checking {verified-written:0} ms); {before:0} ms before the pause")+(tries>1?$"; {tries} tries":"");
        progress("Pit state cleared; sector and out-lap state repaired. Cross the line to start a clean timed lap. Simulation resumed; observing the direct reset.");
        var wait=Stopwatch.StartNew();
        TelemetrySnapshot? resumed=null;
        do{
            var after=Read();
            if(after.ElapsedTime>frozen){
                RequireCoherentObservation(checkpoint.Pose.Position,restoreSpeed?checkpoint.SpeedKmh!.Value:0,after,after.ElapsedTime-frozen);
                if(resumed==null){
                    if(after.Gear!=(restoreSpeed?checkpoint.Gear:0))throw new GateException("Direct reset resumed without the requested gear.");
                    resumed=after;
                }
                if(after.ElapsedTime-frozen>=2){
                    RequireDriver(menu.GameStateAsync(cancellation).GetAwaiter().GetResult());
                    return new(checkpoint.Pose.Position,after.Pose.Position,duration.Elapsed.TotalMilliseconds,
                        restoreSpeed?new(checkpoint.SpeedKmh!.Value,resumed.SpeedKmh??0,checkpoint.Gear,resumed.Gear,gears!.ReadEngineRpm()):null){Timing=timing};
                }
            }
            Thread.Sleep(20);
        }while(wait.ElapsedMilliseconds<6000);
        throw new GateException("Direct pose was written, but two seconds of resumed simulation could not be verified.");
    }
}
