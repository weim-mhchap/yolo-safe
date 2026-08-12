using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using YoloSafe.Infrastructure.Storage;

namespace YoloSafe.App.Views;

public partial class SnapshotPreviewWindow : Window
{
    public SnapshotPreviewWindow(string imagePath)
    {
        InitializeComponent();
        ImagePath = Path.GetFullPath(imagePath);
        DataContext = this;

        OriginalImage.Source = LoadBitmap(ImagePath);
        var inferencePath = SnapshotPathConvention.GetInferencePath(ImagePath);
        if (File.Exists(inferencePath))
        {
            InferenceImage.Source = LoadBitmap(inferencePath);
            InferenceUnavailableText.Visibility = Visibility.Collapsed;
        }
    }

    private static BitmapImage LoadBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public string ImagePath { get; }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();
}
