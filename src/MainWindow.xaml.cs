using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MysticLite;

public partial class MainWindow : Window
{
    private const int LedCount = 26;

    private sealed record Zone(string Name, bool Gpu, int[] Offsets)
    {
        public bool HasBoard => Offsets.Length > 0;
    }

    private sealed record EffectItem(string Name, byte? Board, byte? Gpu);

    private static readonly Zone[] Zones =
    [
        new("Все зоны", true, [MysticLight.JRainbow1, MysticLight.JRainbow2, MysticLight.JRgb1]),
        new("Кулеры ARGB · оба", false, [MysticLight.JRainbow1, MysticLight.JRainbow2]),
        new("ARGB 1", false, [MysticLight.JRainbow1]),
        new("ARGB 2", false, [MysticLight.JRainbow2]),
        new("Лента 12V", false, [MysticLight.JRgb1]),
        new("Видеокарта", true, []),
    ];

    private static readonly EffectItem[] BoardEffects =
        MysticLight.Effects.Select(e => new EffectItem(e.Name, e.Value, null)).ToArray();

    private static readonly EffectItem[] GpuEffects =
        MsiGpu.Effects.Select(e => new EffectItem(e.Name, null, e.Value)).ToArray();

    // Пересечение возможностей платы и видеокарты для режима «Все зоны»
    private static readonly EffectItem[] CommonEffects =
    [
        new("Выключено", 0, 0x01),
        new("Статичный", 1, 0x13),
        new("Дыхание", 2, 0x04),
        new("Мигание", 3, 0x02),
        new("Двойное мигание", 4, 0x03),
        new("Молния", 5, 0x15),
        new("Метеор", 7, 0x16),
        new("Радуга", 25, 0x08),
        new("Волна цвета", 23, 0x1F),
        new("Стек", 36, 0x0D),
        new("Капли", 8, 0x1A),
    ];

    private readonly MysticLight _board = new();
    private readonly MsiGpu _gpu = new();

    private readonly Ellipse[] _leds = new Ellipse[LedCount];
    private readonly DropShadowEffect[] _ledGlows = new DropShadowEffect[LedCount];
    private readonly DispatcherTimer _animTimer;
    private readonly DispatcherTimer _applyDebounce;
    private readonly Random _rng = new();

    private Color _color1 = Colors.Red;
    private Color _color2 = Colors.Black;
    private int _zoneIndex;
    private EffectItem _effect = new("Статичный", 1, 0x13);
    private bool _loading = true;   // снимается после первичной загрузки состояния устройств
    private double _animPhase;

    public MainWindow()
    {
        _applyDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _applyDebounce.Tick += (_, _) => { _applyDebounce.Stop(); ApplyNow(); };

        _animTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _animTimer.Tick += (_, _) => AnimateStrip();

        InitializeComponent();

        BuildLedStrip();
        BuildZoneChips();
        Loaded += (_, _) => Init();
        Closed += (_, _) => { _animTimer.Stop(); _board.Disconnect(); };
    }

    private void Init()
    {
        SpawnStars();

        var boardOk = _board.Connect();
        var gpuOk = _gpu.Connect();

        DeviceLabel.Text = $"ПЛАТА {(boardOk ? "◈ OK" : "◇ НЕТ")} · GPU {(gpuOk ? "◈ OK" : "◇ НЕТ")}";
        StatusLabel.Text = (boardOk, gpuOk) switch
        {
            (true, true) or (false, true) when boardOk => "Готово. Изменения применяются сразу.",
            (true, _) => "Готово. Изменения применяются сразу.",
            (false, true) => $"Плата: {_board.LastError}. GPU доступен.",
            _ => "Устройства не найдены. Закройте MSI Center и перезапустите.",
        };

        if (!boardOk && !gpuOk)
        {
            ZonePanel.IsEnabled = EffectPanel.IsEnabled = false;
            return;
        }

        SelectZone(boardOk ? gpuOk ? 0 : 1 : 5);
        _animTimer.Start();
    }

    // ---------- Построение UI ----------

    private void BuildLedStrip()
    {
        LedStrip.Columns = LedCount;
        for (var i = 0; i < LedCount; i++)
        {
            _ledGlows[i] = new DropShadowEffect { Color = Colors.Black, BlurRadius = 15, ShadowDepth = 0, Opacity = 0.95 };
            _leds[i] = new Ellipse
            {
                Width = 15, Height = 15,
                Fill = new SolidColorBrush(Colors.Black),
                Effect = _ledGlows[i],
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            LedStrip.Children.Add(_leds[i]);
        }
    }

    private void BuildZoneChips()
    {
        for (var i = 0; i < Zones.Length; i++)
        {
            var idx = i;
            var chip = new RadioButton
            {
                Content = Zones[i].Name,
                GroupName = "zones",
                Style = (Style)FindResource("Chip"),
            };
            chip.Checked += (_, _) => { if (!_loading) SelectZone(idx); };
            ZonePanel.Children.Add(chip);
        }
    }

    private static EffectItem[] EffectsFor(Zone zone) =>
        zone switch
        {
            { Gpu: true, HasBoard: true } => CommonEffects,
            { Gpu: true } => GpuEffects,
            _ => BoardEffects,
        };

    private void BuildEffectChips()
    {
        EffectPanel.Children.Clear();
        foreach (var item in EffectsFor(Zones[_zoneIndex]))
        {
            var it = item;
            var chip = new RadioButton
            {
                Content = item.Name,
                GroupName = "effects",
                Style = (Style)FindResource("Chip"),
                IsChecked = item.Name == _effect.Name,
            };
            chip.Checked += (_, _) => { if (!_loading) { _effect = it; UpdateColorControls(); ScheduleApply(); } };
            EffectPanel.Children.Add(chip);
        }
    }

    // ---------- Логика зон ----------

    private void SelectZone(int index)
    {
        _loading = true;
        try
        {
            _zoneIndex = index;
            ((RadioButton)ZonePanel.Children[index]).IsChecked = true;
            var zone = Zones[index];
            var effects = EffectsFor(zone);

            if (zone.Gpu && !_gpu.Available && _gpu.Connect())
                DeviceLabel.Text = DeviceLabel.Text.Replace("GPU ◇ НЕТ", "GPU ◈ OK");

            RainbowCheck.Visibility = zone.HasBoard ? Visibility.Visible : Visibility.Collapsed;

            if (zone.HasBoard && _board.Connected)
            {
                var (effect, c1, c2, brightness, speed, rainbow) = _board.GetZone(zone.Offsets[0]);
                _effect = effects.FirstOrDefault(e => e.Board == effect) ?? effects[1];
                if (c1 is { R: > 0 } or { G: > 0 } or { B: > 0 }) _color1 = c1;
                _color2 = c2;
                BrightSlider.Value = brightness;
                SpeedSlider.Value = speed;
                RainbowCheck.IsChecked = rainbow;
            }
            else if (zone.Gpu && _gpu.Available && _gpu.ReadState() is { } s)
            {
                _effect = effects.FirstOrDefault(e => e.Gpu == s.Effect) ?? effects[1];
                if (s.Color1 is { R: > 0 } or { G: > 0 } or { B: > 0 }) _color1 = s.Color1;
                BrightSlider.Value = s.Brightness * 2;
                SpeedSlider.Value = s.Speed;
            }

            EffectPanel.IsEnabled = zone.HasBoard && _board.Connected || zone.Gpu && _gpu.Available;

            BuildEffectChips();
            UpdateColorControls();
            UpdateSwatches();
            UpdateAccent();
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateColorControls()
    {
        var zone = Zones[_zoneIndex];
        var rainbow = zone.HasBoard && RainbowCheck.IsChecked == true;
        var usesColor2 = _effect.Board is { } b ? MysticLight.UsesSecondColor(b) : _effect.Gpu == 0x14;
        Swatch1.Opacity = rainbow ? 0.3 : 1.0;
        Swatch1.IsEnabled = !rainbow;
        Swatch2.Opacity = !rainbow && usesColor2 ? 1.0 : 0.3;
        Swatch2.IsEnabled = !rainbow && usesColor2;
    }

    private void UpdateSwatches()
    {
        SwatchFill1.Fill = new SolidColorBrush(_color1);
        SwatchFill2.Fill = new SolidColorBrush(_color2);
        Swatch1.ToolTip = "Основной цвет";
        Swatch2.ToolTip = "Второй цвет эффекта";
    }

    // Интерфейс подсвечивается тем же цветом, что и железо
    private void UpdateAccent()
    {
        var c = RainbowCheck.IsChecked == true && Zones[_zoneIndex].HasBoard
            ? Color.FromRgb(0x6C, 0x7B, 0xFF)
            : _color1;
        // Слишком тёмный акцент — поднимаем до читаемого
        if (c.R + c.G + c.B < 90) c = Color.FromRgb((byte)(c.R + 70), (byte)(c.G + 70), (byte)(c.B + 90));
        Resources["AccentColor"] = c;
        Resources["AccentBrush"] = new SolidColorBrush(c);
    }

    // ---------- Применение ----------

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateColorControls();
        UpdateAccent();
        ScheduleApply();
    }

    private void ScheduleApply()
    {
        _applyDebounce.Stop();
        _applyDebounce.Start();
    }

    private void ApplyNow(bool save = false)
    {
        var zone = Zones[_zoneIndex];
        var ok = true;

        if (zone.HasBoard && _effect.Board is { } boardEffect)
        {
            foreach (var offset in zone.Offsets)
                _board.SetZone(offset, boardEffect, _color1, _color2, (int)BrightSlider.Value,
                               (int)SpeedSlider.Value, RainbowCheck.IsChecked == true);
            ok &= _board.Apply(save);
        }

        if (zone.Gpu && _effect.Gpu is { } gpuEffect)
        {
            ok &= _gpu.Apply(gpuEffect, _color1, _color2, (int)(BrightSlider.Value / 2), (int)SpeedSlider.Value);
            if (ok && save) ok &= _gpu.Save();
        }

        StatusLabel.Text = ok
            ? save ? $"Сохранено в железо · {DateTime.Now:HH:mm:ss}" : $"Применено · {DateTime.Now:HH:mm:ss}"
            : "Ошибка записи — устройство недоступно";
    }

    private void Save_Click(object sender, RoutedEventArgs e) => ApplyNow(save: true);

    // ---------- Выбор цвета ----------

    private void Swatch1_Click(object sender, MouseButtonEventArgs e)
    {
        if (PickColor(_color1) is { } c)
        {
            _color1 = c;
            UpdateSwatches();
            UpdateAccent();
            ScheduleApply();
        }
    }

    private void Swatch2_Click(object sender, MouseButtonEventArgs e)
    {
        if (!Swatch2.IsEnabled) return;
        if (PickColor(_color2) is { } c)
        {
            _color2 = c;
            UpdateSwatches();
            ScheduleApply();
        }
    }

    private Color? PickColor(Color current)
    {
        using var dlg = new System.Windows.Forms.ColorDialog
        {
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B),
            FullOpen = true,
        };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
        return Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
    }

    // ---------- Анимация LED-ленты ----------

    private void AnimateStrip()
    {
        var speedFactor = (int)SpeedSlider.Value switch { 0 => 0.5, 2 => 2.2, _ => 1.0 };
        _animPhase += 0.05 * speedFactor;
        var t = _animPhase;
        var brightness = BrightSlider.Value / 10.0;
        var rainbow = RainbowCheck.IsChecked == true && Zones[_zoneIndex].HasBoard;

        for (var i = 0; i < LedCount; i++)
        {
            var pos = (double)i / LedCount;
            var c = EffectColor(_effect.Name, pos, t, rainbow);
            c = Scale(c, brightness);
            ((SolidColorBrush)_leds[i].Fill).Color = c;
            _ledGlows[i].Color = c;
        }
    }

    private Color EffectColor(string name, double pos, double t, bool rainbow)
    {
        switch (name)
        {
            case "Выключено":
                return Colors.Black;
            case "Статичный":
                return rainbow ? Hsv(pos * 360, 1, 1) : _color1;
            case "Дыхание":
            case "Проявление":
                return Scale(Blend(_color2, _color1, 0.5 + 0.5 * Math.Sin(t * 2)), 1);
            case "Мигание":
                return Math.Sin(t * 4) > 0 ? _color1 : Colors.Black;
            case "Двойное мигание":
                var ph = t * 4 % (2 * Math.PI);
                return ph < 0.6 || (ph > 1.0 && ph < 1.6) ? _color1 : Colors.Black;
            case "Радуга":
            case "Радуга MSI":
            case "Волна радуги":
                return Hsv((pos * 360 + t * 60) % 360, 1, 1);
            case "Метеор":
                var head = t * 0.35 % 1.0;
                var dist = (head - pos + 1) % 1.0;
                return Scale(_color1, Math.Max(0, 1 - dist * 5));
            case "Смена цвета":
            case "Пульс цвета":
                return Hsv(t * 40 % 360, 1, 1);
            case "Волна цвета":
            case "Переливание":
                return Blend(_color1, _color2, 0.5 + 0.5 * Math.Sin((pos * 2 + t * 0.7) * Math.PI));
            case "Огонь":
            case "Лава":
                var flick = 0.55 + 0.45 * _rng.NextDouble();
                return Scale(Blend(Colors.OrangeRed, Colors.Yellow, _rng.NextDouble() * 0.35), flick);
            case "Молния":
                return _rng.NextDouble() > 0.965 ? Colors.White : Scale(_color1, 0.12);
            default:
                // Обобщённое превью: бегущий перелив цвета с затуханием
                return Scale(_color1, 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin((pos * 3 - t) * Math.PI)));
        }
    }

    private static Color Blend(Color a, Color b, double k) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));

    private static Color Scale(Color c, double k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
    }

    private static Color Hsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = ((int)(h / 60) % 6) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    // ---------- Космос ----------

    private void SpawnStars()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        for (var i = 0; i < 70; i++)
        {
            var size = _rng.NextDouble() * 1.6 + 0.6;
            var star = new Ellipse
            {
                Width = size, Height = size,
                Fill = new SolidColorBrush(Color.FromArgb((byte)_rng.Next(30, 110), 220, 230, 255)),
            };
            Canvas.SetLeft(star, _rng.NextDouble() * w);
            Canvas.SetTop(star, _rng.NextDouble() * h);
            Stars.Children.Add(star);
        }
    }

    // ---------- Окно ----------

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
