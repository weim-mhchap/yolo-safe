using System.Windows;
using YoloSafe.App.Views;

namespace YoloSafe.App.Services;

public interface ISnapshotPreviewService
{
    void Show(string imagePath);
}

public sealed class SnapshotPreviewService : ISnapshotPreviewService
{
    public void Show(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        var window = new SnapshotPreviewWindow(imagePath)
        {
            Owner = Application.Current?.MainWindow
        };
        window.ShowDialog();
    }
}
