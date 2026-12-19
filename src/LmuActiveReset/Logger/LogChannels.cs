// LMU Active Reset - (c) 2026 anonymous developer.
using System.Buffers.Binary;
using System.Text;

namespace LmuActiveReset.Logger;

/// <summary>The channel groups of the logger's settings (the same groups as the team's previous logger).</summary>
public enum Group
{
    // base channels: always logged
    Controls, Scoring, Suspension, Tyres, Vehicle, Weather, Wheels,
    // extra channels: can be switched off
    Aero_1, Controls_1, Scoring_1, Scoring_2, Suspension_1, Tyres_1, Tyres_2, Vehicle_1, Vehicle_2, Weather_1, Wheels_1, Wheels_2,
}

public enum ChannelKind { Real, Int, Beacon, Ffb }

/// <summary>One logged channel: what MoTeC shows (name, short name, unit, id) and how it is read from a frame.</summary>
internal sealed record LogChannel(string Name, string Short, string Unit, int Id, Group Group, ChannelKind Kind,
    int RateNormal, int RateFull, Func<Frame, double>? Read)
{
    /// <summary>
    /// The channel's rate at a data rate (1 Minimum .. 5 Full). Normal (3) and Full (5) are the rates of the team's logs;
    /// High (4) doubles Normal, Low (2) halves it and Minimum (1) is a fifth of it (never below 1 Hz).
    /// </summary>
    public int Rate(int level)
    {
        if (Kind == ChannelKind.Beacon || RateNormal == RateFull) return RateFull;
        return level switch
        {
            >= 5 => RateFull,
            4 => Math.Min(RateFull, RateNormal * 2),
            3 => RateNormal,
            2 => Math.Max(1, RateNormal / 2),
            _ => Math.Max(1, RateNormal / 5),
        };
    }
}

internal static partial class LogChannels
{
    public static readonly Group[] BaseGroups = [Group.Controls, Group.Scoring, Group.Suspension, Group.Tyres, Group.Vehicle, Group.Weather, Group.Wheels];
    public static readonly Group[] ExtraGroups =
        [Group.Aero_1, Group.Controls_1, Group.Scoring_1, Group.Scoring_2, Group.Suspension_1, Group.Tyres_1, Group.Tyres_2,
         Group.Vehicle_1, Group.Vehicle_2, Group.Weather_1, Group.Wheels_1, Group.Wheels_2];

    public static bool IsBase(Group g) => g <= Group.Wheels;

    /// <summary>What each group holds (shown in the app).</summary>
    public static string Describe(Group g) => g switch
    {
        Group.Controls => "Pedals, steering, steering torque, force feedback",
        Group.Scoring => "Beacon, session time, lap number, delta best",
        Group.Suspension => "Suspension position, ride heights",
        Group.Tyres => "Tyre temperatures, pressures, loads, wear, grip",
        Group.Vehicle => "Speed, RPM, gear, G forces, fuel, engine temps, GPS",
        Group.Weather => "Ambient and track temperature",
        Group.Wheels => "Brake temperatures, wheel speeds",
        Group.Aero_1 => "Wing and ride heights, drag, downforce",
        Group.Controls_1 => "Filtered pedals and steering",
        Group.Scoring_1 => "Lap start time, sector, pits, place, gaps",
        Group.Scoring_2 => "Lap distance, sector and lap times, flags",
        Group.Suspension_1 => "Third springs, suspension forces",
        Group.Tyres_1 => "Carcass and rubber temperatures",
        Group.Tyres_2 => "Contact patch and ground velocities, surface, deflection",
        Group.Vehicle_1 => "Clutch RPM, torque, boost, pitch, roll, battery, hybrid motor",
        Group.Vehicle_2 => "Brake pressures, damage, impacts, flaps, rotations",
        Group.Weather_1 => "Clouds, rain, wetness, wind",
        Group.Wheels_1 => "Lateral and longitudinal tyre forces, toe",
        Group.Wheels_2 => "Camber, wheel detached, wheel height",
        _ => "",
    };

    /// <summary>The hybrid channels: left out of a log of a car without a boost motor (as the team's logs do).</summary>
    public static bool IsHybrid(LogChannel c) =>
        c.Name is "Battery Charge Level" or "Motor State" or "Motor Torque" or "Motor RPM" or "Motor Temp" or "Motor Water Temp";
}

/// <summary>
/// One telemetry frame of the player's car, copied from LMU's shared memory: the car's telemetry (TelemInfoV01), its
/// scoring entry (VehicleScoringInfoV01) and the session's scoring info (ScoringInfoV01). Offsets are those of LMU's SDK.
/// </summary>
internal sealed class Frame
{
    public const int TelemSize = 1888, VehSize = 584, ScoreSize = 548, WheelBase = 848, WheelSize = 260;

    public readonly byte[] Telem = new byte[TelemSize];
    public readonly byte[] Veh = new byte[VehSize];
    public readonly byte[] Score = new byte[ScoreSize];
    public bool HasVeh;
    public float Ffb;
    public long Ticks;              // Stopwatch time the frame was read

    // worked out by the recorder
    public double RealtimeLoss, MaxStraight, MinCorner;
    public readonly int[] TerrainIdx = new int[4];

    public void CopyFrom(Frame o)
    {
        Buffer.BlockCopy(o.Telem, 0, Telem, 0, TelemSize);
        Buffer.BlockCopy(o.Veh, 0, Veh, 0, VehSize);
        Buffer.BlockCopy(o.Score, 0, Score, 0, ScoreSize);
        HasVeh = o.HasVeh; Ffb = o.Ffb; Ticks = o.Ticks;
        RealtimeLoss = o.RealtimeLoss; MaxStraight = o.MaxStraight; MinCorner = o.MinCorner;
        Array.Copy(o.TerrainIdx, TerrainIdx, 4);
    }

    public double T(int o) => BinaryPrimitives.ReadDoubleLittleEndian(Telem.AsSpan(o));
    public int Ti(int o) => BinaryPrimitives.ReadInt32LittleEndian(Telem.AsSpan(o));
    public int Tb(int o) => Telem[o];
    public float Tf(int o) => BinaryPrimitives.ReadSingleLittleEndian(Telem.AsSpan(o));
    public double W(int w, int o) => T(WheelBase + w * WheelSize + o);
    public int Wb(int w, int o) => Telem[WheelBase + w * WheelSize + o];

    public double V(int o) => HasVeh ? BinaryPrimitives.ReadDoubleLittleEndian(Veh.AsSpan(o)) : 0;
    public int Vi(int o) => HasVeh ? BinaryPrimitives.ReadInt32LittleEndian(Veh.AsSpan(o)) : 0;
    public int Vs(int o) => HasVeh ? BinaryPrimitives.ReadInt16LittleEndian(Veh.AsSpan(o)) : 0;
    public int Vb(int o) => HasVeh ? Veh[o] : 0;
    public int Vsb(int o) => HasVeh ? (sbyte)Veh[o] : 0;

    public double S(int o) => BinaryPrimitives.ReadDoubleLittleEndian(Score.AsSpan(o));
    public int Si(int o) => BinaryPrimitives.ReadInt32LittleEndian(Score.AsSpan(o));
    public int Sb(int o) => Score[o];
    public int Ssb(int o) => (sbyte)Score[o];

    // ---------------------------------------------------------------- frequently used fields
    public double ET => T(12);
    public int LapNumber => Ti(20);
    public double LapStartET => T(24);
    public double PosX => T(160);
    public double PosY => T(168);
    public double PosZ => T(176);
    public double Speed { get { double x = T(184), y = T(192), z = T(200); return Math.Sqrt(x * x + y * y + z * z); } }
    public bool InRealtime => Score[115] != 0;
    public int Session => Si(64);
    public bool InPits => Vb(198) != 0;
    public double CurSector1 => V(176);
    public double CurSector2 => V(184);
    public double VehLapStartET => V(256);
    public int MotorState => Tb(744);

    /// <summary>Steering wheel angle: the steering input times half the wheel's range (physical, else visual).</summary>
    public double SteeringWheelDeg
    {
        get
        {
            double range = Tf(692);
            if (!(range > 0)) range = Tf(660);
            return range > 0 ? T(404) * range / 2 : 0;
        }
    }

    // orientation rows mOri[3] at 232 (3 doubles each): column z is the car's back, column x its left side
    public double Pitch => Math.Asin(Math.Clamp(-T(232 + 24 + 16), -1, 1));
    public double Roll => Math.Asin(Math.Clamp(T(232 + 24), -1, 1));
    public double WindSpeed { get { double x = S(244), y = S(252), z = S(260); return Math.Sqrt(x * x + y * y + z * z); } }
    public double WindHeading => Math.Atan2(S(244), S(260));

    public int Terrain(int w) => TerrainIdx[w];

    public string Vehicle => Text(Telem, 32, 64);
    public string Track => Text(Telem, 96, 64);
    public string Driver => HasVeh ? Text(Veh, 4, 32) : "";
    public string PlayerName => Text(Score, 116, 32);
    public string VehicleClass => HasVeh ? Text(Veh, 200, 32) : "";
    public string TerrainName(int w) => Text(Telem, WheelBase + w * WheelSize + 160, 16);

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);     // v0.19.15: one instance (read per frame)

    public static string Text(byte[] b, int at, int len)
    {
        int end = at;
        while (end < at + len && b[end] != 0) end++;
        try { return StrictUtf8.GetString(b, at, end - at).Trim(); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b, at, end - at).Trim(); }
    }
}
