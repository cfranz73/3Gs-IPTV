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
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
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
        _hideBarTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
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
        var cursorInside = true;
        if (GetCursorPos(out var cursor))
        {
            var moved = cursor.X != _lastCursor.X || cursor.Y != _lastCursor.Y;
            _lastCursor = cursor;

            var handle = new WindowInteropHelper(this).Handle;
            // Inside means one of this app's windows is what's actually under the cursor, within
            // this pop-out's bounds — another program's window on top of it counts as outside.
            // (Matched by process, not owner chain: the VideoView overlay hosting the controls
            // isn't reliably owned by this window.)
            var hit = WindowFromPoint(cursor);
            var ownWindow = false;
            if (hit != IntPtr.Zero)
            {
                GetWindowThreadProcessId(hit, out var pid);
                ownWindow = pid == (uint)Environment.ProcessId;
            }

            cursorInside = ownWindow && handle != IntPtr.Zero && GetWindowRect(handle, out var r) &&
                cursor.X >= r.Left && cursor.X < r.Right && cursor.Y >= r.Top && cursor.Y < r.Bottom;

            if (moved && cursorInside)
            {
                ShowControls();
            }
        }

        // Cursor outside the window: hide immediately (unless mid-drag, e.g. on the volume slider).
        if (!cursorInside && Mouse.LeftButton != MouseButtonState.Pressed)
        {
            PopoutControlBar.Visibility = Visibility.Collapsed;
        }
        // Keep the bar up while the pointer is on it (e.g. dragging the volume slider).
        else if (PopoutControlBar.IsMouseOver)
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
