using System.Runtime.InteropServices;
using YoloSafe.Infrastructure.Pipeline;

namespace YoloSafe.Infrastructure.Alerts;

public interface IAlarmSink
{
    ValueTask PublishAsync(PipelineAlarm alarm, CancellationToken cancellationToken = default);
}

public interface IAlarmSoundPlayer
{
    void Play(string? waveFilePath);
}

/// <summary>Plays one asynchronous Windows sound for each newly raised alarm.</summary>
public sealed class SoundAlarmSink : IAlarmSink
{
    private readonly IAlarmSoundPlayer _player;
    private readonly string? _waveFilePath;

    public SoundAlarmSink(string? waveFilePath = null, IAlarmSoundPlayer? player = null)
    {
        _waveFilePath = waveFilePath;
        _player = player ?? new WindowsAlarmSoundPlayer();
    }

    public ValueTask PublishAsync(PipelineAlarm alarm, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        cancellationToken.ThrowIfCancellationRequested();
        _player.Play(_waveFilePath);
        return ValueTask.CompletedTask;
    }

    private sealed class WindowsAlarmSoundPlayer : IAlarmSoundPlayer
    {
        private const uint SoundAsync = 0x0001;
        private const uint SoundFileName = 0x00020000;
        private const uint SoundAlias = 0x00010000;

        public void Play(string? waveFilePath)
        {
            var sound = string.IsNullOrWhiteSpace(waveFilePath) ? "SystemExclamation" : waveFilePath;
            var flags = SoundAsync | (string.IsNullOrWhiteSpace(waveFilePath) ? SoundAlias : SoundFileName);
            _ = PlaySound(sound, IntPtr.Zero, flags);
        }

        [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = false)]
        private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);
    }
}
