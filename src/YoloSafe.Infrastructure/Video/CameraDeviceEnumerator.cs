using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace YoloSafe.Infrastructure.Video;

public sealed record CameraDeviceInfo(int Index, string Name)
{
    public string DisplayName => $"{Name}（设备 {Index}）";
}

public interface ICameraDeviceEnumerator
{
    IReadOnlyList<CameraDeviceInfo> Enumerate();
}

public sealed class EmptyCameraDeviceEnumerator : ICameraDeviceEnumerator
{
    public IReadOnlyList<CameraDeviceInfo> Enumerate() => [];
}

/// <summary>Enumerates Windows DirectShow video-input devices in the same index order used by OpenCV DSHOW.</summary>
public sealed class DirectShowCameraDeviceEnumerator : ICameraDeviceEnumerator
{
    private static readonly Guid VideoInputDeviceCategory = new("860BB310-5D01-11D0-BD3B-00A0C911CE86");
    private static readonly Guid PropertyBagId = new("55272A00-42CB-11CE-8135-00AA004BB851");

    public IReadOnlyList<CameraDeviceInfo> Enumerate()
    {
        var devices = new List<CameraDeviceInfo>();
        object? deviceEnumeratorObject = null;
        IEnumMoniker? monikers = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86"), throwOnError: true)!;
            deviceEnumeratorObject = Activator.CreateInstance(type);
            var deviceEnumerator = (ICreateDevEnum)deviceEnumeratorObject!;
            var category = VideoInputDeviceCategory;
            if (deviceEnumerator.CreateClassEnumerator(ref category, out monikers, 0) != 0 || monikers is null)
            {
                return devices;
            }

            var buffer = new IMoniker[1];
            while (monikers.Next(1, buffer, IntPtr.Zero) == 0)
            {
                var moniker = buffer[0];
                object? propertyBagObject = null;
                try
                {
                    var propertyBagId = PropertyBagId;
                    moniker.BindToStorage(null!, null!, ref propertyBagId, out propertyBagObject);
                    var value = new object();
                    var name = ((IPropertyBag)propertyBagObject).Read("FriendlyName", ref value, IntPtr.Zero) == 0
                        ? value?.ToString()
                        : null;
                    devices.Add(new CameraDeviceInfo(devices.Count,
                        string.IsNullOrWhiteSpace(name) ? $"摄像头 {devices.Count}" : name));
                }
                catch (Exception) when (OperatingSystem.IsWindows())
                {
                    devices.Add(new CameraDeviceInfo(devices.Count, $"摄像头 {devices.Count}"));
                }
                finally
                {
                    if (propertyBagObject is not null && Marshal.IsComObject(propertyBagObject)) Marshal.ReleaseComObject(propertyBagObject);
                    if (Marshal.IsComObject(moniker)) Marshal.ReleaseComObject(moniker);
                }
            }
        }
        catch (Exception) when (OperatingSystem.IsWindows())
        {
            return devices;
        }
        finally
        {
            if (monikers is not null && Marshal.IsComObject(monikers)) Marshal.ReleaseComObject(monikers);
            if (deviceEnumeratorObject is not null && Marshal.IsComObject(deviceEnumeratorObject)) Marshal.ReleaseComObject(deviceEnumeratorObject);
        }

        return devices;
    }

    [ComImport]
    [Guid("29840822-5B84-11D0-BD3B-00A0C911CE86")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICreateDevEnum
    {
        [PreserveSig]
        int CreateClassEnumerator(ref Guid category, out IEnumMoniker? enumerator, int flags);
    }

    [ComImport]
    [Guid("55272A00-42CB-11CE-8135-00AA004BB851")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyBag
    {
        [PreserveSig]
        int Read([MarshalAs(UnmanagedType.LPWStr)] string propertyName, [In, Out, MarshalAs(UnmanagedType.Struct)] ref object value, IntPtr errorLog);

        [PreserveSig]
        int Write([MarshalAs(UnmanagedType.LPWStr)] string propertyName, [In, MarshalAs(UnmanagedType.Struct)] ref object value);
    }
}
