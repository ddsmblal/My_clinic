using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace My_clinic
{
    /// <summary>
    /// الجولة التعريفية المصورة: 8 شرائح تظهر تلقائياً في أول تشغيل على الجهاز،
    /// ويمكن فتحها في أي وقت من قائمة "💡 جولة تعريفية".
    /// الرسوم مرسومة في XAML، وصور الأسنان تُؤخذ من مجلد treatments بجانب البرنامج
    /// (كل Image لها Tag بصيغة "المجلد/رقم السن").
    /// </summary>
    public partial class TipsWindow : Window
    {
        private static string ShownFile => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "tips_shown.txt");

        /// <summary>هل ظهرت الجولة سابقاً على هذا الجهاز؟</summary>
        public static bool WasShown
        {
            get
            {
                try { return File.Exists(ShownFile); }
                catch { return true; } // عند تعذر القراءة لا نزعج المستخدم بالجولة في كل تشغيل
            }
        }

        private static void SetShown(bool shown)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ShownFile)!);
                if (shown) File.WriteAllText(ShownFile, DateTime.Now.ToString("yyyy/MM/dd"));
                else if (File.Exists(ShownFile)) File.Delete(ShownFile);
            }
            catch { }
        }

        private readonly UIElement[] _slides;
        private int _index;

        /// <param name="firstRun">في أول تشغيل يكون "لا تُظهر الجولة عند التشغيل" محدداً افتراضياً</param>
        public TipsWindow(bool firstRun = false)
        {
            InitializeComponent();
            _slides = Slides.Children.OfType<UIElement>().ToArray();
            DontShowAgainCheck.IsChecked = firstRun || WasShown;
            LoadToothImages(Slides);
            Closed += (_, _) => SetShown(DontShowAgainCheck.IsChecked == true);
            ShowSlide(0);
        }

        private static void LoadToothImages(DependencyObject root)
        {
            string baseDir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "treatments");
            foreach (var image in FindImages(root))
            {
                if (image.Tag is not string tag) continue;
                string path = System.IO.Path.Combine(baseDir, tag.Replace('/', System.IO.Path.DirectorySeparatorChar) + ".png");
                if (!File.Exists(path)) continue; // صورة ناقصة لا تمنع عرض الشريحة
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad; // لا يُبقي الملف مقفلاً
                    bitmap.UriSource = new Uri(path, UriKind.Absolute);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    image.Source = bitmap;
                }
                catch { }
            }
        }

        private static System.Collections.Generic.IEnumerable<Image> FindImages(DependencyObject parent)
        {
            foreach (object child in LogicalTreeHelper.GetChildren(parent))
            {
                if (child is not DependencyObject dep) continue;
                if (dep is Image image) yield return image;
                foreach (var nested in FindImages(dep)) yield return nested;
            }
        }

        private void ShowSlide(int index)
        {
            _index = Math.Clamp(index, 0, _slides.Length - 1);
            for (int i = 0; i < _slides.Length; i++)
                _slides[i].Visibility = i == _index ? Visibility.Visible : Visibility.Collapsed;

            bool last = _index == _slides.Length - 1;
            PrevButton.IsEnabled = _index > 0;
            NextButton.Content = last ? "✔ ابدأ العمل" : "التالي ←";
            SkipButton.Visibility = last ? Visibility.Collapsed : Visibility.Visible;

            Dots.ItemsSource = Enumerable.Range(0, _slides.Length).Select(i => new Ellipse
            {
                Width = i == _index ? 12 : 8,
                Height = i == _index ? 12 : 8,
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = i == _index
                    ? new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))
                    : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1))
            }).ToList();
        }

        private void Prev_Click(object sender, RoutedEventArgs e) => ShowSlide(_index - 1);

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_index == _slides.Length - 1) Close();
            else ShowSlide(_index + 1);
        }

        private void Skip_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            // الأسهم: في الواجهة العربية "←" تعني التالي
            if (e.Key == System.Windows.Input.Key.Left) { ShowSlide(_index + 1); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Right) { ShowSlide(_index - 1); e.Handled = true; }
            base.OnKeyDown(e);
        }
    }
}
