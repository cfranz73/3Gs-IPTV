using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace EyePeeOnMyTV.Dialogs;

/// <summary>
/// A resizable, independent video window for one channel. Owns its own MediaPlayer (sharing the
/// app's LibVLC instance), so the main window is free to play something else. Has its own
/// volume / mute / equalizer controls, which act only on this window's player.
/// </summary>
public partial class PopoutWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private NativePoint _lastCursor;
    private DateTime _lastActivity;
    private readonly MediaPlayer _player;
    private readonly DispatcherTimer _hideBarTimer;
    private EqualizerWindow? _equalizerWindow;
    private bool _desiredMute;
    private bool _isFullscreen;
    private WindowState _prevState;
    private WindowStyle _prevStyle;

    public PopoutWindow(LibVLC libVlc, string channelName, string streamUrl, int volume, bool muted)
    {
        InitializeComponent();
        Title = channelName;

        _desiredMute = muted;
        VolumeSlider.Value = volume;
        MuteButton.Content = muted ? "🔇" : "🔊";

        _player = new MediaPlayer(libVlc) { Volume = volume };
        PopoutVideoView.MediaPlayer = _player;

        // LibVLC creates a fresh audio output per Play(), so volume/mute are reasserted once
        // playback has actually started (same reasoning as MainWindow.MediaPlayer_Playing).
        _player.Playing += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _player.Volume = (int)VolumeSlider.Value;
            _player.Mute = _desiredMute;
        });

        Loaded += (_, _) =>
        {
            using var media = new Media(libVlc, new Uri(streamUrl));
            _player.Play(media);
        };

        // Polls the real cursor position instead of relying on routed mouse events: the video and
        // overlay live in detached native windows (WPF airspace), so no WPF mouse event fires over
        // them while this window isn't the active one. Polling is what lets hovering over an
        // inactive pop-out bring the controls back, and drives the 5-second auto-hide.
        _hideBarTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _hideBarTimer.Tick += HideBarTimer_Tick;
        GetCursorPos(out _lastCursor);
        _lastActivity = DateTime.UtcNow;
        _hideBarTimer.Start();

        Activated += (_, _) => ShowControls();

        KeyDown += (_, e) =>
        {
            if (e.Key is Key.F or Key.F11)
            {
                ToggleFullscreen();
            }
            else if (e.Key == Key.M)
            {
                ToggleMute();
            }
            else if (e.Key == Key.Escape && _isFullscreen)
            {
                ToggleFullscreen();
            }
        };

        Closed += (_, _) =>
        {
            _hideBarTimer.Stop();
            _equalizerWindow?.Close();
            _player.Stop();
            PopoutVideoView.MediaPlayer = null;
            _player.Dispose();
        };
    }

    private void ShowControls()
    {
        PopoutControlBar.Visibility = Visibility.Visible;
        _lastActivity = DateTime.UtcNow;
    }

    private void HideBarTimer_Tick(object? sender, EventArgs e)
    {
        if (GetCursorPos(out var cursor))
        {
            var moved = cursor.X != _lastCursor.X || cursor.Y != _lastCursor.Y;
            _lastCursor = cursor;

            var handle = new WindowInteropHelper(this).Handle;
            if (moved && handle != IntPtr.Zero && GetWindowRect(handle, out var r) &&
                cursor.X >= r.Left && cursor.X < r.Right && cursor.Y >= r.Top && cursor.Y < r.Bottom)
            {
                ShowControls();
            }
        }

        // Keep the bar up while the pointer is on it (e.g. dragging the volume slider).
        if (PopoutControlBar.IsMouseOver)
        {
            _lastActivity = DateTime.UtcNow;
        }
        else if (DateTime.UtcNow - _lastActivity >= TimeSpan.FromSeconds(5))
        {
            PopoutControlBar.Visibility = Visibility.Collapsed;
        }
    }

    private void PopoutRoot_MouseMove(object sender, MouseEventArgs e) => ShowControls();

    private void PopoutRoot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        ShowControls();

        if (e.ClickCount == 2 && !PopoutControlBar.IsMouseOver)
        {
            ToggleFullscreen();
        }
    }

    // Wheel anywhere over the video adjusts volume in 5-point steps, same as the main window.
    private void PopoutRoot_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + (e.Delta > 0 ? 5 : -5), 0, 100);
        e.Handled = true;
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e) => ToggleMute();

    private void ToggleMute()
    {
        _desiredMute = !_desiredMute;
        _player.Mute = _desiredMute;
        MuteButton.Content = _desiredMute ? "🔇" : "🔊";
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Fires during InitializeComponent before _player exists.
        if (_player is null)
        {
            return;
        }

        _player.Volume = (int)e.NewValue;
        if (e.NewValue > 0 && _desiredMute)
        {
            _desiredMute = false;
            _player.Mute = false;
            MuteButton.Content = "🔊";
        }
    }

    private void EqButton_Click(object sender, RoutedEventArgs e)
    {
        if (_equalizerWindow is null || !_equalizerWindow.IsLoaded)
        {
            _equalizerWindow = new EqualizerWindow(_player) { Owner = this };
            _equalizerWindow.Show();
        }
        else
        {
            _equalizerWindow.Activate();
        }
    }

    private void FullscreenButton_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _prevState = WindowState;
            _prevStyle = WindowStyle;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
        }
        else
        {
            WindowStyle = _prevStyle;
            WindowState = _prevState;
            _isFullscreen = false;
        }
    }
}
