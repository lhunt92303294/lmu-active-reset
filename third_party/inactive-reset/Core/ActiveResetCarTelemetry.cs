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
            CopyPlayerParts(telemetry: true);
            if (ReadByte(_offsets.PlayerHasVehicle) == 0) return null;
            var f = _carFields ??= CarFields.From(_offsets);
            int player = ReadByte(_offsets.PlayerVehicleIdx);
            if (player >= 104) throw new SharedMemoryException("Invalid SDK player index.");
            var t = _offsets.TelemInfo + player * _offsets.TelemInfoStride;
            int wheels = t + f.Wheel, stride = f.WheelStride;
            double[] PerWheel(int field)
            {
                var v = new double[4];
                for (var i = 0; i < 4; i++) v[i] = ReadDouble(wheels + i * stride + field);
                return v;
            }
            bool[] PerWheelFlag(int field)
            {
                var v = new bool[4];
                for (var i = 0; i < 4; i++) v[i] = ReadByte(wheels + i * stride + field) != 0;
                return v;
            }
            double[] Celsius(double[] kelvin)
            {
                for (var i = 0; i < 4; i++) kelvin[i] -= 273.15;
                return kelvin;
            }
            var dents = new byte[8];
            for (var i = 0; i < 8; i++) dents[i] = ReadByte(t + f.Dents + i);
            var (vehicle, _) = FindPlayerScoring();
            return new CarTelemetry(
                ElapsedTime: ReadDouble(t + _offsets.TelemElapsedTime),
                VehicleName: vehicle,
                Fuel: ReadDouble(t + f.Fuel),
                FuelCapacity: ReadDouble(t + f.FuelCapacity),
                BatteryFraction: ReadDouble(t + f.Battery),
                StateOfCharge: ReadSingle(t + f.SoC),
                VirtualEnergy: ReadSingle(t + f.VirtualEnergy),
                WaterCelsius: ReadDouble(t + EngineWaterTemp),
                OilCelsius: ReadDouble(t + EngineOilTemp),
                BrakeCelsius: PerWheel(WheelBrakeTemp),
                Wear: PerWheel(f.Wear),
                SurfaceCelsius: Celsius(PerWheel(f.Temperature + 8)),   // centre
                CarcassCelsius: Celsius(PerWheel(f.Carcass)),
                Dents: dents,
                Detached: ReadByte(t + f.Detached) != 0,
                Flat: PerWheelFlag(f.Flat),
                WheelDetached: PerWheelFlag(f.WheelDetached),
                // mSpeedLimiter (unsigned char) sits right before mFuelCapacity in TelemInfoV01 (604 / 608)
                SpeedLimiter: ReadByte(t + f.FuelCapacity - 4) != 0 ? 1 : 0,
                // TelemWheelV01.mBrakePressure (0-1), right after mBrakeTemp
                BrakePressure: PerWheel(WheelBrakePressure),
                // Active Reset patch 28 (v0.11.8): TelemWheelV01.mPressure (kPa), right before mTemperature[3]
                TyrePressure: PerWheel(f.Temperature - 8),
                // Active Reset patch 34 (v0.16.4): for the lap record (exact lap times for MoTeC files)
                LapNumber: ReadInt32(t + f.LapNumber),
                LapStartET: ReadDouble(t + TelemLapStartET),
                TrackName: ReadAscii(t + f.TrackName, f.TrackNameSize));
        }
    }

    // v0.19.15: the field offsets ReadCar needs, looked up in the layout once per reader (they were looked up by name on
    // every read, ten times a second)
    private CarFields? _carFields;

    private sealed record CarFields(int Wheel, int WheelStride, int Dents, int Fuel, int FuelCapacity, int Battery, int SoC,
        int VirtualEnergy, int Detached, int LapNumber, int TrackName, int TrackNameSize,
        int Wear, int Temperature, int Carcass, int Flat, int WheelDetached)
    {
        public static CarFields From(SharedMemoryOffsets offsets)
        {
            var info = offsets.Layout.GetProperty("telemInfo");
            var wheel = offsets.Layout.GetProperty("wheel");
            static int I(JsonElement o, string name) => o.GetProperty(name).GetInt32();
            return new CarFields(I(info, "mWheel"), I(info, "wheelStride"), I(info, "mDentSeverity"), I(info, "mFuel"),
                I(info, "mFuelCapacity"), I(info, "mBatteryChargeFraction"), I(info, "mSoC"), I(info, "mVirtualEnergy"),
                I(info, "mDetached"), I(info, "mLapNumber"), I(info, "mTrackName"), I(info, "mTrackNameSize"),
                I(wheel, "mWear"), I(wheel, "mTemperature"), I(wheel, "mTireCarcassTemperature"), I(wheel, "mFlat"), I(wheel, "mDetached"));
        }
    }

    /// <summary>
    /// v0.19.15: copies only the parts of the shared memory ReadCar and ReadLapScoring read - the player flags, the scoring
    /// info, the scoring entries of the cars in the session and (with <paramref name="telemetry"/>) the player's telemetry
    /// entry - in one hold of LMU's lock, as one consistent frame. That is about 60 KB of the 325 KB layout, so LMU's lock
    /// is held a fraction of the time. The rest of the copy buffer keeps older data that these reads never look at.
    /// </summary>
    private void CopyPlayerParts(bool telemetry)
    {
        _gate.Copy(() =>
        {
            CopyRange(_offsets.ScoringInfo, _offsets.VehScoringInfo - _offsets.ScoringInfo);
            int count = Math.Clamp(ReadInt32(_offsets.ScoringInfo + _offsets.NumVehicles), 0, 104);
            CopyRange(_offsets.VehScoringInfo, count * _offsets.VehScoringInfoStride);
            int flagsFrom = Math.Min(_offsets.PlayerHasVehicle, _offsets.PlayerVehicleIdx);
            CopyRange(flagsFrom, Math.Max(_offsets.PlayerHasVehicle, _offsets.PlayerVehicleIdx) - flagsFrom + 1);
            if (!telemetry || ReadByte(_offsets.PlayerHasVehicle) == 0) return;
            int player = ReadByte(_offsets.PlayerVehicleIdx);
            if (player < 104) CopyRange(_offsets.TelemInfo + player * _offsets.TelemInfoStride, _offsets.TelemInfoStride);
        });
    }

    private void CopyRange(int offset, int length)
    {
        if (length <= 0) return;
        Bounds(offset, length);
        Marshal.Copy(_view + offset, _copy, offset, length);
    }

    private float ReadSingle(int offset)
    {
        Bounds(offset, 4);
        return BitConverter.ToSingle(_copy, offset);
    }
}
