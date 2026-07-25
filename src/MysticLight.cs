using HidSharp;
using System.Windows.Media;

namespace MysticLite;

// Контроллер Mystic Light на материнской плате (HID, VID 0x1462).
// Протокол «185 байт» разобран в OpenRGB (MSIMysticLight185Controller):
// feature report 0x52 — настройки всех зон разом + байт сохранения во флеш.
// Зона (10 байт): [эффект, R,G,B, (яркость<<2)|скорость, R2,G2,B2, флаги, padding]
internal sealed class MysticLight
{
    private const int VendorId = 0x1462;
    private const int PacketLength = 185;
    private const byte ReportId = 0x52;
    private const int SaveOffset = 184;

    // Смещения зон в пакете (у MAG B760M MORTAR WIFI задействованы эти три)
    public const int JRgb1 = 1;
    public const int JRainbow1 = 31;
    public const int JRainbow2 = 42;

    public static readonly (string Name, byte Value)[] Effects =
    [
        ("Выключено", 0),
        ("Статичный", 1),
        ("Дыхание", 2),
        ("Мигание", 3),
        ("Двойное мигание", 4),
        ("Молния", 5),
        ("Метеор", 7),
        ("Капля воды", 8),
        ("Радуга MSI", 9),
        ("Пульс цвета", 21),
        ("Смена цвета", 22),
        ("Волна цвета", 23),
        ("Бегущий огонь", 24),
        ("Радуга", 25),
        ("Волна радуги", 26),
        ("Визор", 27),
        ("Случайный", 31),
        ("Стек", 36),
        ("Огонь", 38),
        ("Лава", 39),
    ];

    // Эффекты, в которых контроллер использует второй цвет
    public static bool UsesSecondColor(byte effect) => effect is 2 or 3 or 4 or 21 or 22 or 23 or 24 or 27 or 36;

    private HidStream? _stream;
    private byte[] _packet = new byte[PacketLength];

    public bool Connected => _stream is not null;
    public string LastError { get; private set; } = "";

    public bool Connect()
    {
        if (_stream is not null) return true;
        try
        {
            var device = DeviceList.Local.GetHidDevices(VendorId)
                .FirstOrDefault(d =>
                {
                    try { return d.GetProductName().Contains("MYSTIC", StringComparison.OrdinalIgnoreCase); }
                    catch { return false; }
                });
            if (device is null) { LastError = "устройство не найдено"; return false; }
            if (!device.TryOpen(out var stream)) { LastError = "устройство занято"; return false; }
            _stream = stream;
            if (!ReadState()) { LastError = "ошибка чтения состояния"; return false; }
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Disconnect();
            return false;
        }
    }

    public void Disconnect()
    {
        try { _stream?.Dispose(); } catch { }
        _stream = null;
    }

    // Читаем текущее состояние всех зон — правим только свои, остальное не трогаем
    public bool ReadState()
    {
        if (_stream is null) return false;
        try
        {
            var buf = new byte[PacketLength];
            buf[0] = ReportId;
            _stream.GetFeature(buf);
            _packet = buf;
            return true;
        }
        catch
        {
            Disconnect();
            return false;
        }
    }

    public (byte Effect, Color Color1, Color Color2, int Brightness, int Speed, bool RainbowColor) GetZone(int offset)
    {
        var p = _packet;
        return (p[offset],
                Color.FromRgb(p[offset + 1], p[offset + 2], p[offset + 3]),
                Color.FromRgb(p[offset + 5], p[offset + 6], p[offset + 7]),
                p[offset + 4] >> 2 & 0x1F,
                p[offset + 4] & 0x03,
                (p[offset + 8] & 0x80) == 0);
    }

    public void SetZone(int offset, byte effect, Color color1, Color color2, int brightness, int speed, bool rainbowColor)
    {
        var p = _packet;
        p[offset] = effect;
        p[offset + 1] = color1.R;
        p[offset + 2] = color1.G;
        p[offset + 3] = color1.B;
        p[offset + 4] = (byte)(Math.Clamp(brightness, 0, 10) << 2 | Math.Clamp(speed, 0, 2));
        p[offset + 5] = color2.R;
        p[offset + 6] = color2.G;
        p[offset + 7] = color2.B;
        if (rainbowColor)
            p[offset + 8] &= 0x7F;   // бит 7 = 0: контроллер сам перебирает цвета
        else
            p[offset + 8] |= 0x80;   // бит 7 = 1: использовать заданные цвета
    }

    // Отправка как у Mystic Light/OpenRGB: эхо текущего состояния, затем новое
    public bool Apply(bool saveToFlash)
    {
        if (_stream is null && !Connect()) return false;
        try
        {
            var current = new byte[PacketLength];
            current[0] = ReportId;
            _stream!.GetFeature(current);
            current[SaveOffset] = (byte)(saveToFlash ? 1 : 0);
            _stream.SetFeature(current);

            _packet[0] = ReportId;
            _packet[SaveOffset] = (byte)(saveToFlash ? 1 : 0);
            _stream.SetFeature(_packet);
            return true;
        }
        catch
        {
            Disconnect();
            return false;
        }
    }
}
