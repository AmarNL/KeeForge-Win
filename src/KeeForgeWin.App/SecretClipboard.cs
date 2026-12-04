using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace KeeForgeWin.App;

/// <summary>Copies secrets outside Windows and KDE clipboard history, and clears them after 30 seconds.</summary>
public sealed class SecretClipboard(IClipboard clipboard)
{
    public const int Seconds = 30;
    private string? _copied;
    private DispatcherTimer? _timer;

    public async Task Copy(string text)
    {
        var item = DataTransferItem.CreateText(text);
        if (OperatingSystem.IsWindows())
            foreach (var name in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                item.Set(DataFormat.CreateBytesPlatformFormat(name), new byte[4]);
        else if (OperatingSystem.IsLinux())
            item.Set(DataFormat.CreateBytesPlatformFormat("x-kde-passwordManagerHint"), "secret"u8.ToArray());
        var data = new DataTransfer();
        data.Add(item);
        await clipboard.SetDataAsync(data);
        _copied = text;
        _timer?.Stop();
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(Seconds), DispatcherPriority.Normal, async (_, _) => await Clear());
        _timer.Start();
    }

    /// <summary>Clears the clipboard only if it still holds what was copied here.</summary>
    public async Task Clear()
    {
        _timer?.Stop();
        if (_copied is not { } mine) return;
        _copied = null;
        if (await clipboard.TryGetTextAsync() == mine) await clipboard.ClearAsync();
    }
}
