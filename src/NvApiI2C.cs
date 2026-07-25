using System.Runtime.InteropServices;

namespace MysticLite;

// Минимальный мост к NvAPI для I2C-обмена с RGB-контроллером на видеокарте NVIDIA.
// Повторяет путь OpenRGB (i2c_smbus_nvapi): порт 1, скорость по умолчанию,
// адрес устройства сдвигается на бит. Интерфейсы nvapi64.dll получаются
// через nvapi_QueryInterface по известным идентификаторам.
internal sealed class NvApiI2C
{
    private const uint IdInitialize = 0x0150E828;
    private const uint IdEnumPhysicalGpus = 0xE5AC921F;
    private const uint IdI2CWriteEx = 0x283AC65A;
    private const uint IdI2CReadEx = 0x4D7B0709;

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitializeDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EnumGpusDelegate(IntPtr[] handles, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int I2CExDelegate(IntPtr gpu, ref NvI2CInfoV3 info, ref uint unknown);

    // Раскладка NV_I2C_INFO_V3 (x64): version = sizeof | (3 << 16)
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvI2CInfoV3
    {
        public uint Version;
        public uint DisplayMask;
        public byte IsDdcPort;
        public byte DevAddress;
        public IntPtr RegAddress;
        public uint RegAddrSize;
        public IntPtr Data;
        public uint Size;
        public uint Speed;
        public uint SpeedKhz;
        public byte PortId;
        public uint IsPortIdSet;
    }

    private readonly I2CExDelegate _write;
    private readonly I2CExDelegate _read;
    private readonly IntPtr _gpu;

    private NvApiI2C(I2CExDelegate write, I2CExDelegate read, IntPtr gpu)
    {
        _write = write;
        _read = read;
        _gpu = gpu;
    }

    public static NvApiI2C? TryCreate()
    {
        try
        {
            var init = Get<InitializeDelegate>(IdInitialize);
            var enumGpus = Get<EnumGpusDelegate>(IdEnumPhysicalGpus);
            var write = Get<I2CExDelegate>(IdI2CWriteEx);
            var read = Get<I2CExDelegate>(IdI2CReadEx);
            if (init is null || enumGpus is null || write is null || read is null) return null;
            if (init() != 0) return null;

            var handles = new IntPtr[64];
            if (enumGpus(handles, out var count) != 0 || count < 1) return null;

            return new NvApiI2C(write, read, handles[0]);
        }
        catch
        {
            return null;
        }
    }

    private static T? Get<T>(uint id) where T : Delegate
    {
        var ptr = QueryInterface(id);
        return ptr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }

    public unsafe bool WriteByte(byte devAddress, byte register, byte value)
    {
        byte reg = register;
        byte val = value;
        var info = MakeInfo(devAddress, &reg, &val, 1);
        uint unknown = 0;
        return _write(_gpu, ref info, ref unknown) == 0;
    }

    public unsafe bool ReadByte(byte devAddress, byte register, out byte value)
    {
        byte reg = register;
        byte val = 0;
        var info = MakeInfo(devAddress, &reg, &val, 1);
        uint unknown = 0;
        var ok = _read(_gpu, ref info, ref unknown) == 0;
        value = val;
        return ok;
    }

    private static unsafe NvI2CInfoV3 MakeInfo(byte devAddress, byte* reg, byte* data, uint size)
    {
        return new NvI2CInfoV3
        {
            Version = (uint)Marshal.SizeOf<NvI2CInfoV3>() | (3u << 16),
            DisplayMask = 0,
            IsDdcPort = 0,
            DevAddress = (byte)(devAddress << 1),
            RegAddress = (IntPtr)reg,
            RegAddrSize = 1,
            Data = (IntPtr)data,
            Size = size,
            Speed = 0xFFFF,
            SpeedKhz = 0,        // NVAPI_I2C_SPEED_DEFAULT = 0
            PortId = 1,          // RGB-контроллеры MSI сидят на порту 1
            IsPortIdSet = 1,
        };
    }
}
