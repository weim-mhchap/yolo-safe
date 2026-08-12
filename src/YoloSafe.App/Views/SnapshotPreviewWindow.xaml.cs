using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace YoloSafe.App.Views;

public partial class SnapshotPreviewWindow : Window
{
    public SnapshotPreviewWindow(string imagePath)
    {
        InitializeComponent();
        ImagePath = Path.GetFullPath(imagePath);
        DataContext = this;

        using var stream = File.OpenRead(ImagePath);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        PreviewImage.Source = bitmap;
    }

    public string ImagePath { get; }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();
}
