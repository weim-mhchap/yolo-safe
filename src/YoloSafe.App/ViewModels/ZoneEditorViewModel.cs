using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YoloSafe.App.Models;

namespace YoloSafe.App.ViewModels;

public partial class ZoneEditorViewModel : ObservableObject
{
    private double _canvasWidth = 1;
    private double _canvasHeight = 1;
    [ObservableProperty] private string zoneName = "检测区域 1";
    [ObservableProperty] private bool enabled = true;
    [ObservableProperty] private double inputX;
    [ObservableProperty] private double inputY;

    public ObservableCollection<ZonePoint> Points { get; } = [];
    public bool IsValid => Points.Count >= 3;

    public void SetCanvasSize(double width, double height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        _canvasWidth = width;
        _canvasHeight = height;
    }

    public void AddPoint(double x, double y)
    {
        Points.Add(new ZonePoint(Math.Clamp(x / _canvasWidth, 0, 1), Math.Clamp(y / _canvasHeight, 0, 1)));
        OnPropertyChanged(nameof(IsValid));
    }

    public void LoadNormalized(IEnumerable<ZonePoint> points)
    {
        Points.Clear();
        foreach (var point in points) Points.Add(new ZonePoint(Math.Clamp(point.X, 0, 1), Math.Clamp(point.Y, 0, 1)));
        OnPropertyChanged(nameof(IsValid));
    }

    [RelayCommand]
    private void AddInputPoint() => AddPoint(InputX, InputY);

    [RelayCommand]
    private void Clear()
    {
        Points.Clear();
        OnPropertyChanged(nameof(IsValid));
    }
}
