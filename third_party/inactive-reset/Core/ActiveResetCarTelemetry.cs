// Active Reset patch 5 (v0.8.0): the player's car state from LMU's shared memory (read-only), used to find, check and
// verify the car-state values Basic reset restores (fuel, energy, battery, temperatures, tyre wear, damage).
using System.Runtime.InteropServices;
using System.Text.Json;
namespace InactiveReset.Core;

public sealed record CarTelemetry(
    double ElapsedTime, string VehicleName,
    double Fuel, double FuelCapacity, double BatteryFraction, double StateOfCharge, double VirtualEnergy,
    double WaterCelsius, double OilCelsius,
    double[] BrakeCelsius, double[] Wear, double[] SurfaceCelsius, double[] CarcassCelsius,
    byte[] Dents, bool Detached, bool[] Flat, bool[] WheelDetached, double SpeedLimiter = 0, double[]? BrakePressure = null,
    double[]? TyrePressure = null, int LapNumber = 0, double LapStartET = 0, string TrackName = "")
{
    /// <summary>Bodywork damage, a detached part, a flat or a lost wheel (null = undamaged).</summary>
    public string? DamageIssue =>
        Detached || WheelDetached.Any(d => d) ? "a part of the car is detached"
        : Flat.Any(f => f) ? "a tyre is flat"
        : Dents.Any(d => d > 0) ? "the bodywork is damaged"
        : null;
}

public sealed partial class SharedMemoryReader
{
    // Not in shared-memory.json: TelemInfoV01 / TelemWheelV01 of the rF2-style SDK header (#pragma pack 4), placed
    // between fields that are in the json (mGear 352 .. mUnfilteredThrottle 388; wheel mSuspForce 16 .. mRotation 40).
    private const int EngineWaterTemp = 364, EngineOilTemp = 372, WheelBrakeTemp = 24, WheelBrakePressure = 32;
    // Active Reset patch 34 (v0.16.4): TelemInfoV01.mLapStartET (double) follows mLapNumber (long at 20)
    private const int TelemLapStartET = 24;

    /// <summary>The player's car state, or null without a player car.</summary>
    public CarTelemetry? ReadCar()
    {
        lock (_readLock)
        {
            ObjectDisposedException.ThrowIf(_view == 0, this);
            _gate.Copy(() => Marshal.Copy(_view, _copy, 0, _copy.Length));
            if (ReadByte(_offsets.PlayerHasVehicle) == 0) return null;
            int player = ReadByte(_offsets.PlayerVehicleIdx);
            if (player >= 104) throw new SharedMemoryException("Invalid SDK player index.");
            var t = _offsets.TelemInfo + player * _offsets.TelemInfoStride;
            var info = _offsets.Layout.GetProperty("telemInfo");
            var wheelLayout = _offsets.Layout.GetProperty("wheel");
            int I(JsonElement o, string name) => o.GetProperty(name).GetInt32();
            int wheels = t + I(info, "mWheel"), stride = I(info, "wheelStride");
            double[] PerWheel(Func<int, double> read) => Enumerable.Range(0, 4).Select(i => read(wheels + i * stride)).ToArray();
            var dents = new byte[8];
            for (var i = 0; i < 8; i++) dents[i] = ReadByte(t + I(info, "mDentSeverity") + i);
            var (vehicle, _) = FindPlayerScoring();
            return new CarTelemetry(
                ElapsedTime: ReadDouble(t + _offsets.TelemElapsedTime),
                VehicleName: vehicle,
                Fuel: ReadDouble(t + I(info, "mFuel")),
                FuelCapacity: ReadDouble(t + I(info, "mFuelCapacity")),
                BatteryFraction: ReadDouble(t + I(info, "mBatteryChargeFraction")),
                StateOfCharge: ReadSingle(t + I(info, "mSoC")),
                VirtualEnergy: ReadSingle(t + I(info, "mVirtualEnergy")),
                WaterCelsius: ReadDouble(t + EngineWaterTemp),
                OilCelsius: ReadDouble(t + EngineOilTemp),
                BrakeCelsius: PerWheel(w => ReadDouble(w + WheelBrakeTemp)),
                Wear: PerWheel(w => ReadDouble(w + I(wheelLayout, "mWear"))),
                SurfaceCelsius: PerWheel(w => ReadDouble(w + I(wheelLayout, "mTemperature") + 8) - 273.15),   // centre
                CarcassCelsius: PerWheel(w => ReadDouble(w + I(wheelLayout, "mTireCarcassTemperature")) - 273.15),
                Dents: dents,
                Detached: ReadByte(t + I(info, "mDetached")) != 0,
                Flat: Enumerable.Range(0, 4).Select(i => ReadByte(wheels + i * stride + I(wheelLayout, "mFlat")) != 0).ToArray(),
                WheelDetached: Enumerable.Range(0, 4).Select(i => ReadByte(wheels + i * stride + I(wheelLayout, "mDetached")) != 0).ToArray(),
                // mSpeedLimiter (unsigned char) sits right before mFuelCapacity in TelemInfoV01 (604 / 608)
                SpeedLimiter: ReadByte(t + I(info, "mFuelCapacity") - 4) != 0 ? 1 : 0,
                // TelemWheelV01.mBrakePressure (0-1), right after mBrakeTemp
                BrakePressure: PerWheel(w => ReadDouble(w + WheelBrakePressure)),
                // Active Reset patch 28 (v0.11.8): TelemWheelV01.mPressure (kPa), right before mTemperature[3]
                TyrePressure: PerWheel(w => ReadDouble(w + I(wheelLayout, "mTemperature") - 8)),
                // Active Reset patch 34 (v0.16.4): for the lap record (exact lap times for MoTeC files)
                LapNumber: ReadInt32(t + I(info, "mLapNumber")),
                LapStartET: ReadDouble(t + TelemLapStartET),
                TrackName: ReadAscii(t + I(info, "mTrackName"), I(info, "mTrackNameSize")));
        }
    }

    private float ReadSingle(int offset)
    {
        Bounds(offset, 4);
        return BitConverter.ToSingle(_copy, offset);
    }
}
