using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EyePeeOnMyTV.Models;
using EyePeeOnMyTV.Services;

namespace EyePeeOnMyTV.Dialogs;

public partial class SettingsWindow : Window
{
    private Color _accentColor;

    // The color active when this dialog opened — restored to Application.Current.Resources if the
    // dialog is dismissed without saving (see Window_Closing), so a color picked mid-session but
    // then cancelled doesn't linger applied app-wide.
    private readonly Color _originalAccentColor;

    // Same revert-on-cancel treatment as _originalAccentColor, for the same reason: Always on Top
    // applies live to Owner.Topmost on every click (see AlwaysOnTopToggle_Click) rather than
    // waiting for Save, so cancelling needs to put the window back the way it found it.
    private readonly bool _originalAlwaysOnTop;

    // Settings this dialog never exposes its own controls for (favorites, sidebar width, last
    // viewed channel — all owned/updated elsewhere in MainWindow). SaveButton_Click builds a
    // brand-new AppSettings from scratch, so these have to be carried forward explicitly or Save
    // would silently reset them to their defaults.
    private readonly AppSettings _originalSettings;

    // Supplied by MainWindow: re-downloads the channel list immediately and returns a status line.
    private readonly Func<Task<string>>? _refreshChannels;

    public SettingsWindow(AppSettings currentSettings, Func<Task<string>>? refreshChannels = null)
    {
        InitializeComponent();

        _refreshChannels = refreshChannels;
        RefreshNowButton.IsEnabled = refreshChannels is not null;
        RefreshDaysBox.Text = currentSettings.ChannelRefreshDays.ToString();
        UpdateLastRefreshedText();

        _originalSettings = currentSettings;
        _originalAccentColor = ParseAccentColor(currentSettings.AccentColor);
        _originalAlwaysOnTop = currentSettings.AlwaysOnTop;

        M3uUrlBox.Text = currentSettings.M3uUrl;
        XtreamServerBox.Text = currentSettings.Xtream.ServerUrl;
        XtreamUsernameBox.Text = currentSettings.Xtream.Username;
        XtreamPasswordBox.Password = currentSettings.Xtream.Password;
        XtreamPortBox.Text = currentSettings.Xtream.Port;

        SetAccentColor(ParseAccentColor(currentSettings.AccentColor));
        PlayLastViewedToggle.IsChecked = currentSettings.PlayLastViewedChannelOnStartup;
        AlwaysOnTopToggle.IsChecked = currentSettings.AlwaysOnTop;

        foreach (var epgUrl in currentSettings.EpgUrls)
        {
            AddEpgRow(epgUrl);
        }

        // Checking a radio button fires PlaylistModeRadio_Checked, which shows/hides the two
        // mode panels — set this last so the initial panel visibility reflects the loaded mode.
        if (currentSettings.PlaylistMode == PlaylistSourceMode.XtreamCodes)
        {
            XtreamModeRadio.IsChecked = true;
        }
        else
        {
            M3uModeRadio.IsChecked = true;
        }
    }

    private void PlaylistModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        // Guard needed because both radios' Checked handlers can fire during construction
        // before M3uPanel/XtreamPanel are guaranteed non-null — InitializeComponent() always
        // runs first in the constructor, though, so this is mostly defensive.
        if (M3uPanel is null || XtreamPanel is null)
        {
            return;
        }

        var useXtream = ReferenceEquals(sender, XtreamModeRadio);
        M3uPanel.Visibility = useXtream ? Visibility.Collapsed : Visibility.Visible;
        XtreamPanel.Visibility = useXtream ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDaysBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private void UpdateLastRefreshedText()
    {
        var last = ChannelCacheService.GetLastRefreshedUtc();
        LastRefreshedText.Text = last is null
            ? "Last refreshed: never"
            : $"Last refreshed: {last.Value.ToLocalTime():g}";
    }

    private async void RefreshNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_refreshChannels is null)
        {
            return;
        }

        RefreshNowButton.IsEnabled = false;
        RefreshStatusText.Text = "Refreshing…";
        try
        {
            RefreshStatusText.Text = await _refreshChannels();
        }
        catch (Exception ex)
        {
            RefreshStatusText.Text = $"Refresh failed: {ex.Message}";
        }

        UpdateLastRefreshedText();
        RefreshNowButton.IsEnabled = true;
    }

    private void AccentColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            Color = System.Drawing.Color.FromArgb(_accentColor.R, _accentColor.G, _accentColor.B),
            FullOpen = true,
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            SetAccentColor(Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
        }
    }

    /// <summary>
    /// Updates this dialog's own swatch/hex preview AND applies the color live to the shared
    /// Application.Current.Resources["UserAccentBrush"] resource immediately — not just after
    /// Save. Every {DynamicResource UserAccentBrush} consumer (the favorite star and
    /// favorites-filter button in MainWindow, the Search placeholder, and this dialog's own
    /// startup-resume toggle) re-resolves that resource the instant it changes, so this is what
    /// makes all of them — including the toggle, previously the one holdout — update in the same
    /// instant the user picks a color, with Settings still open, instead of only once the dialog
    /// closes. Window_Closing reverts this if the dialog ends up cancelled rather than saved.
    /// </summary>
    private void SetAccentColor(Color color)
    {
        _accentColor = color;
        AccentColorSwatch.Background = new SolidColorBrush(color);
        AccentColorHexText.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        Application.Current.Resources["UserAccentBrush"] = new SolidColorBrush(color);
    }

    /// <summary>
    /// Applies live to Owner (MainWindow) the instant it's clicked, same as SetAccentColor does
    /// for the color picker — not deferred until Save — so the window's actual layering changes
    /// while Settings is still open. WPF already flips AlwaysOnTopToggle.IsChecked before Click
    /// fires (it's a ToggleButton), so reading it here reflects the new state. Window_Closing
    /// reverts this to _originalAlwaysOnTop if the dialog ends up cancelled rather than saved, and
    /// SaveButton_Click is what actually persists it.
    /// </summary>
    private void AlwaysOnTopToggle_Click(object sender, RoutedEventArgs e)
    {
        if (Owner is Window owner)
        {
            owner.Topmost = AlwaysOnTopToggle.IsChecked == true;
        }
    }

    private static Color ParseAccentColor(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return (Color)ColorConverter.ConvertFromString("#39FF14");
        }
    }

    private void AddEpgRowButton_Click(object sender, RoutedEventArgs e) => AddEpgRow(string.Empty);

    private void AddEpgRow(string url)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var textBox = new TextBox { Text = url, Tag = "EpgUrl" };
        Grid.SetColumn(textBox, 0);

        var removeButton = new Button
        {
            Content = "✕",
            Margin = new Thickness(6, 0, 0, 0),
            Style = (Style)FindResource("SmallIconButtonStyle"),
        };
        Grid.SetColumn(removeButton, 1);
        removeButton.Click += (_, _) => EpgRowsPanel.Children.Remove(row);

        row.Children.Add(textBox);
        row.Children.Add(removeButton);
        EpgRowsPanel.Children.Add(row);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(RefreshDaysBox.Text.Trim(), out var refreshDays) || refreshDays < 0)
        {
            ErrorText.Text = "Enter the number of days between channel list refreshes (0 = every launch).";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        var settings = new AppSettings
        {
            PlaylistMode = XtreamModeRadio.IsChecked == true ? PlaylistSourceMode.XtreamCodes : PlaylistSourceMode.M3uUrl,
            M3uUrl = M3uUrlBox.Text.Trim(),
            Xtream = new XtreamCodesCredentials
            {
                ServerUrl = XtreamServerBox.Text.Trim(),
                Username = XtreamUsernameBox.Text.Trim(),
                Password = XtreamPasswordBox.Password,
                Port = XtreamPortBox.Text.Trim(),
            },
            EpgUrls = CollectEpgUrls(),
            AccentColor = $"#{_accentColor.R:X2}{_accentColor.G:X2}{_accentColor.B:X2}",
            PlayLastViewedChannelOnStartup = PlayLastViewedToggle.IsChecked == true,
            AlwaysOnTop = AlwaysOnTopToggle.IsChecked == true,
            SidebarWidth = _originalSettings.SidebarWidth,
            FavoriteChannelIds = _originalSettings.FavoriteChannelIds,
            LastViewedChannelId = _originalSettings.LastViewedChannelId,
            ChannelHistoryIds = _originalSettings.ChannelHistoryIds,
            Volume = _originalSettings.Volume,
            Muted = _originalSettings.Muted,
            ChannelRefreshDays = refreshDays,
        };

        var error = Validate(settings);
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        SettingsService.Save(settings);
        DialogResult = true;
    }

    private List<string> CollectEpgUrls()
    {
        var urls = new List<string>();
        foreach (var child in EpgRowsPanel.Children)
        {
            if (child is Grid row && row.Children.Count > 0 && row.Children[0] is TextBox textBox)
            {
                var url = textBox.Text.Trim();
                if (!string.IsNullOrEmpty(url))
                {
                    urls.Add(url);
                }
            }
        }

        return urls;
    }

    /// <summary>
    /// Basic non-empty / plausible-URL validation per the spec — not a live connectivity check.
    /// Empty EPG rows are silently skipped (CollectEpgUrls already filters them out), matching
    /// "support zero, one, or many EPG entries"; only a non-empty row with a malformed URL fails.
    /// </summary>
    private static string? Validate(AppSettings settings)
    {
        if (settings.PlaylistMode == PlaylistSourceMode.M3uUrl)
        {
            if (string.IsNullOrWhiteSpace(settings.M3uUrl))
            {
                return "Enter an M3U playlist URL.";
            }

            if (!IsValidHttpUrl(settings.M3uUrl))
            {
                return "The M3U playlist URL doesn't look like a valid http(s) URL.";
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(settings.Xtream.ServerUrl) || !IsValidHttpUrl(settings.Xtream.ServerUrl))
            {
                return "Enter a valid Xtream Codes server URL (e.g. http://server.example.com).";
            }

            if (string.IsNullOrWhiteSpace(settings.Xtream.Username))
            {
                return "Enter your Xtream Codes username.";
            }

            if (string.IsNullOrWhiteSpace(settings.Xtream.Password))
            {
                return "Enter your Xtream Codes password.";
            }

            if (!string.IsNullOrWhiteSpace(settings.Xtream.Port) && !int.TryParse(settings.Xtream.Port, out _))
            {
                return "Port must be a number.";
            }
        }

        foreach (var epgUrl in settings.EpgUrls)
        {
            if (!IsValidHttpUrl(epgUrl))
            {
                return $"This EPG URL doesn't look valid: {epgUrl}";
            }
        }

        return null;
    }

    private static bool IsValidHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
    }

    /// <summary>
    /// Catches every way this dialog can end without saving — Cancel, Escape, or the title bar's
    /// own close button (which sets DialogResult to null, not false, and doesn't go through
    /// CancelButton_Click/Window_KeyDown at all) — in one place, and reverts everything that
    /// applies itself live while the dialog is open (the accent-color preview from SetAccentColor,
    /// the Topmost state from AlwaysOnTopToggle_Click) back to what was active when the dialog
    /// opened. Save (DialogResult == true) leaves both as-is, since those are already the values
    /// that were just persisted.
    /// </summary>
    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DialogResult != true)
        {
            Application.Current.Resources["UserAccentBrush"] = new SolidColorBrush(_originalAccentColor);

            if (Owner is Window owner)
            {
                owner.Topmost = _originalAlwaysOnTop;
            }
        }
    }
}
