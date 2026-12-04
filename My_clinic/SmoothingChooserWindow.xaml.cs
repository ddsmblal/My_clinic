using My_clinic.Utils;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace My_clinic
{
    /// <summary>
    /// مقارنة درجات النعومة (0..5) على جزء من الصورة الملتقطة بالحجم الحقيقي، واختيار الافتراضية.
    /// النعومة تُحسب على الجزء المعروض فقط (مع هامش) فتكون المعاينة سريعة.
    /// </summary>
    public partial class SmoothingChooserWindow : Window
    {
        public int SelectedLevel { get; private set; } = -1;

        private readonly ushort[] _pixels;
        private readonly int _width, _height;
        private readonly Border[] _cards = new Border[IosbConverter.MaxSmoothing + 1];

        public SmoothingChooserWindow(ushort[] pixels, int width, int height, int? currentLevel)
        {
            InitializeComponent();
            WindowSizing.FitToScreen(this); // لا تتجاوز الشاشة (يبقى زر الإغلاق ظاهراً)
            _pixels = pixels;
            _width = width;
            _height = height;
            Loaded += async (_, __) => await BuildPreviews(currentLevel);
        }

        private async Task BuildPreviews(int? currentLevel)
        {
            // جزء من وسط الصورة (حيث الأسنان غالباً) بالحجم الحقيقي
            const int cw = 360, ch = 300, margin = 14;
            int cx = Math.Clamp(_width / 2 - cw / 2, 0, Math.Max(0, _width - cw));
            int cy = Math.Clamp(_height / 2 - ch / 2, 0, Math.Max(0, _height - ch));
            int w = Math.Min(cw, _width), h = Math.Min(ch, _height);

            // نقص الجزء + هامش حتى لا تتأثر حواف المعاينة
            int ex = Math.Max(0, cx - margin), ey = Math.Max(0, cy - margin);
            int ew = Math.Min(_width - ex, w + 2 * margin), eh = Math.Min(_height - ey, h + 2 * margin);
            var region = new ushort[ew * eh];
            for (int y = 0; y < eh; y++)
                Array.Copy(_pixels, (ey + y) * _width + ex, region, y * ew, ew);

            var previews = await Task.Run(() => Enumerable.Range(0, IosbConverter.MaxSmoothing + 1)
                .Select(level =>
                {
                    var smooth = IosbConverter.Smooth(region, ew, eh, level);
                    var crop = new ushort[w * h];
                    for (int y = 0; y < h; y++)
                        Array.Copy(smooth, (cy - ey + y) * ew + (cx - ex), crop, y * w, w);
                    var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray16, null, crop, w * 2);
                    bmp.Freeze();
                    return bmp;
                }).ToList());

            LoadingText.Visibility = Visibility.Collapsed;
            for (int level = 0; level < previews.Count; level++)
            {
                int lv = level;
                var card = new Border
                {
                    Margin = new Thickness(6),
                    Padding = new Thickness(4),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(3),
                    BorderBrush = Brushes.Transparent,
                    Background = new SolidColorBrush(Color.FromRgb(0x26, 0x2C, 0x33)),
                    Cursor = Cursors.Hand
                };
                var panel = new DockPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = $"{lv} - {IosbConverter.SmoothingNames[lv]}" + (lv == currentLevel ? "  (الحالية)" : ""),
                    Foreground = Brushes.White,
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(4, 0, 4, 4)
                });
                DockPanel.SetDock(panel.Children[0], Dock.Top);
                panel.Children.Add(new Image
                {
                    Source = previews[lv],
                    Stretch = Stretch.Uniform,
                    FlowDirection = FlowDirection.LeftToRight
                });
                card.Child = panel;
                card.MouseLeftButtonUp += (_, __) => Select(lv);
                _cards[lv] = card;
                PreviewGrid.Children.Add(card);
            }

            Select(currentLevel ?? SmoothingSettings.FallbackLevel);
        }

        private void Select(int level)
        {
            SelectedLevel = level;
            for (int i = 0; i < _cards.Length; i++)
                if (_cards[i] != null)
                    _cards[i].BorderBrush = i == level ? new SolidColorBrush(Color.FromRgb(0x66, 0xBB, 0x6A)) : Brushes.Transparent;
            SelectedText.Text = $"المختارة: {level} - {IosbConverter.SmoothingNames[level]}";
            SaveButton.IsEnabled = true;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedLevel < 0) return;
            SmoothingSettings.Level = SelectedLevel;
            DialogResult = true;
        }
    }
}
