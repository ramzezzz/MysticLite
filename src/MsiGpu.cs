using System.Windows.Media;

namespace MysticLite;

// RGB-контроллер на видеокартах MSI (чип на I2C-адресе 0x68 шины GPU).
// Протокол разобран в OpenRGB (MSIGPUController): регистры режима, цветов,
// яркости и скорости; запись в 0x3F сохраняет настройку в чип.
internal sealed class MsiGpu
{
    private const byte Address = 0x68;

    private const byte RegMode = 0x22;
    private const byte RegUnknown = 0x26;
    private const byte RegR1 = 0x30, RegG1 = 0x31, RegB1 = 0x32;
    private const byte RegR2 = 0x27, RegG2 = 0x28, RegB2 = 0x29;
    private const byte RegR3 = 0x2A, RegG3 = 0x2B, RegB3 = 0x2C;
    private const byte RegBrightness = 0x36;
    private const byte RegSpeed = 0x38;
    private const byte RegSave = 0x3F;

    // Скорость: индекс 0..2 → значение регистра
    private static readonly byte[] SpeedValues = [0x04, 0x02, 0x01];

    public static readonly (string Name, byte Value)[] Effects =
    [
        ("Выключено", 0x01),
        ("Статичный", 0x13),
        ("Дыхание", 0x04),
        ("Мигание", 0x02),
        ("Двойное мигание", 0x03),
        ("Радуга", 0x08),
        ("Магия", 0x07),
        ("Патруль", 0x05),
        ("Поток", 0x06),
        ("Молния", 0x15),
        ("Волна", 0x1F),
        ("Метеор", 0x16),
        ("Стек", 0x0D),
        ("Ритм", 0x0B),
        ("Течение", 0x09),
        ("Вихрь", 0x0F),
        ("Скручивание", 0x11),
        ("Переливание", 0x1D),
        ("Проявление", 0x14),
        ("Капли дождя", 0x1A),
    ];

    private NvApiI2C? _i2c;
    public bool Available { get; private set; }

    public bool Connect()
    {
        if (Available) return true;
        _i2c ??= NvApiI2C.TryCreate();
        if (_i2c is null) return false;

        // Спящая видеокарта может не ответить на I2C с первого раза — пробуем несколько раз
        for (var attempt = 0; attempt < 4 && !Available; attempt++)
        {
            if (attempt > 0) Thread.Sleep(150);
            Available = _i2c.ReadByte(Address, RegMode, out _);
        }
        return Available;
    }

    public (byte Effect, Color Color1, int Brightness, int Speed)? ReadState()
    {
        if (_i2c is null || !Available) return null;
        if (!_i2c.ReadByte(Address, RegMode, out var mode)) return null;
        _i2c.ReadByte(Address, RegR1, out var r);
        _i2c.ReadByte(Address, RegG1, out var g);
        _i2c.ReadByte(Address, RegB1, out var b);
        _i2c.ReadByte(Address, RegBrightness, out var bright);
        _i2c.ReadByte(Address, RegSpeed, out var speedReg);
        var speed = Array.IndexOf(SpeedValues, speedReg);
        return (mode, Color.FromRgb(r, g, b), Math.Clamp(bright / 20, 0, 5), speed < 0 ? 1 : speed);
    }

    // brightness 0..5 (регистр хранит 0..100 с шагом 20), speed 0..2
    public bool Apply(byte effect, Color color1, Color color2, int brightness, int speed)
    {
        if (_i2c is null || !Available) return false;

        var ok = _i2c.WriteByte(Address, RegUnknown, 0x00);
        // «Проявление» (fade-in) использует пару цветов в других регистрах
        if (effect == 0x14)
        {
            ok &= _i2c.WriteByte(Address, RegR2, color1.R);
            ok &= _i2c.WriteByte(Address, RegG2, color1.G);
            ok &= _i2c.WriteByte(Address, RegB2, color1.B);
            ok &= _i2c.WriteByte(Address, RegR3, color2.R);
            ok &= _i2c.WriteByte(Address, RegG3, color2.G);
            ok &= _i2c.WriteByte(Address, RegB3, color2.B);
        }
        else
        {
            ok &= _i2c.WriteByte(Address, RegR1, color1.R);
            ok &= _i2c.WriteByte(Address, RegG1, color1.G);
            ok &= _i2c.WriteByte(Address, RegB1, color1.B);
        }

        ok &= _i2c.WriteByte(Address, RegBrightness, (byte)(Math.Clamp(brightness, 0, 5) * 20));
        ok &= _i2c.WriteByte(Address, RegSpeed, SpeedValues[Math.Clamp(speed, 0, 2)]);
        ok &= _i2c.WriteByte(Address, RegMode, effect);
        return ok;
    }

    public bool Save() => _i2c is not null && Available && _i2c.WriteByte(Address, RegSave, 0x01);
}
