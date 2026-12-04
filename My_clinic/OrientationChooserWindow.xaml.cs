using My_clinic.Utils;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace My_clinic
{
    /// <summary>
    /// ضبط اتجاه صورة السنسور (تدوير/انعكاس) لموقع في الفم، ثم حفظه ليُطبق تلقائياً بعد ذلك
    /// </summary>
    public partial class OrientationChooserWindow : Window
    {
        public ImageOrientation Orientation { get; private set; }

        private readonly string _locationKey;
        private readonly BitmapSource _source;

        public OrientationChooserWindow(ushort[] pixels, int width, int height, string locationKey, ImageOrientation? current)
        {
            InitializeComponent();
            WindowSizing.FitToScreen(this); // لا تتجاوز الشاشة (يبقى زر الإغلاق ظاهراً)
            _locationKey = locationKey;
            _source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null, pixels, width * 2);
            _source.Freeze();
            Orientation = current ?? ImageOrientation.Identity;

            bool upper = locationKey[0] is '1' or '2';
            LocationText.Text = "📍 " + OrientationSettings.LocationName(locationKey);
            HintText.Text = (upper
                    ? "أسنان الفك العلوي: اجعل التيجان للأسفل والجذور للأعلى."
                    : "أسنان الفك السفلي: اجعل التيجان للأعلى والجذور للأسفل.")
                + " وبحسب العرض المعتاد للأشعة: يمين المريض على يسار الشاشة."
                + "\nبعد الحفظ تُطبَّق هذه الحركة تلقائياً على كل صور هذا الموقع.";
            (upper ? CrownGuideBottom : CrownGuideTop).Visibility = Visibility.Visible;

            UpdatePreview();
        }

        private void UpdatePreview()
        {
            // نفس ترتيب ImageOrientation.Apply: انعكاس أفقي ثم تدوير مع عقارب الساعة
            var group = new TransformGroup();
            if (Orientation.Flip) group.Children.Add(new ScaleTransform(-1, 1));
            if (Orientation.Rotation != 0) group.Children.Add(new RotateTransform(Orientation.Rotation));
            var tb = new TransformedBitmap(_source, group);
            tb.Freeze();
            PreviewImage.Source = tb;
        }

        private void RotateLeft_Click(object sender, RoutedEventArgs e) { Orientation = Orientation.RotateLeft(); UpdatePreview(); }
        private void RotateRight_Click(object sender, RoutedEventArgs e) { Orientation = Orientation.RotateRight(); UpdatePreview(); }
        private void MirrorH_Click(object sender, RoutedEventArgs e) { Orientation = Orientation.MirrorHorizontal(); UpdatePreview(); }
        private void MirrorV_Click(object sender, RoutedEventArgs e) { Orientation = Orientation.MirrorVertical(); UpdatePreview(); }
        private void Reset_Click(object sender, RoutedEventArgs e) { Orientation = ImageOrientation.Identity; UpdatePreview(); }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            OrientationSettings.Set(_locationKey, Orientation);
            DialogResult = true;
        }
    }
}
