using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using SptLauncher.Services;

namespace SptLauncher;

public partial class MainWindow : Window
{
    private enum ServerState { Connecting, Online, Offline }

    private readonly Settings _settings = Settings.Load();
    private readonly ServerManager _server = new();
    private readonly ObservableCollection<MiniProfile> _profiles = [];
    private Dictionary<string, string> _editions = [];
    private SptApi? _api;
    private MiniProfile? _current;
    private string? _serverVersion;
    private string? _eftVersion;
    private string? _lastError;
    private ServerState _serverState = ServerState.Connecting;
    private CancellationTokenSource? _initCts;
    private bool _ready;
    private bool _busy;
    private bool _gameRunning;
    private bool _suppressSelection;
    private bool _closing;
    private bool _hasCustomLogo;

    // ---------------- 自绘标题栏 ----------------

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        BeginMoveDrag(e);
    }

    private void OnWindowMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    /// <summary>无边框窗口：让点击穿透到窗口本身去处理缩放（盖子层只是命中区，窗口内容在下面）。</summary>
    private void OnEdgePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        var dir = (sender as Control)?.Tag switch
        {
            "N" => WindowEdge.North,
            "S" => WindowEdge.South,
            "W" => WindowEdge.West,
            "E" => WindowEdge.East,
            "NW" => WindowEdge.NorthWest,
            "NE" => WindowEdge.NorthEast,
            "SW" => WindowEdge.SouthWest,
            "SE" => WindowEdge.SouthEast,
            _ => (WindowEdge?)null,
        };

        if (dir is null) return;

        // 关键：先把按下事件转交给窗口，BeginResizeDrag 才能拿到合法的指针捕获
        e.Handled = false;
        BeginResizeDrag(dir.Value, e);
    }

    private void OnWindowClose(object? sender, RoutedEventArgs e) => HideToTray();

    public MainWindow()
    {
        InitializeComponent();
        SystemDecorations = SystemDecorations.None;
        LoadCustomImages();

        // 卡片是纯 XAML 占位，文案需在构造期填一次（之后切语言由 RefreshLocalizedTexts 刷新）
        ForgeCardTitle.Text = Loc.T("forgeCard");
        ForgeCardHint.Text = Loc.T("forgeCardHint");
        ProfileCardTitle.Text = Loc.T("profileCard");
        ProfileCardHint.Text = Loc.T("profileCardHint");
        GithubCardTitle.Text = Loc.T("githubCard");
        GithubCardHint.Text = Loc.T("githubCardHint");
        OpenErrorLogButton.Content = Loc.T("openErrorLog");

        // 窗口变窄时收起左下角的大字 logo，把宽度让给版本信息，避免文字被截成一截。
        // 有自定义图片 logo 时只收图片，文字版自始至终都不出现。
        SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 1260;
            if (_hasCustomLogo)
            {
                LogoImage.IsVisible = !narrow;
                LogoText.IsVisible = false;
            }
            else
            {
                LogoImage.IsVisible = false;
                LogoText.IsVisible = !narrow;
            }
        };

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        LauncherVersionText.Text = version is null ? "" : $"{version.Major}.{version.Minor}.{version.Build}";

        ProfileMenuList.ItemsSource = _profiles;

        PlayButton.Click += async (_, _) => await PlayAsync();
        RetryButton.Click += async (_, _) => await InitAsync();
        RefreshButton.Click += async (_, _) => await RefreshSafeAsync();
        OpenGameFolderButton.Click += (_, _) => OpenPath(_settings.ResolveGamePath());
        OpenLogButton.Click += (_, _) => OpenTextFile(Settings.ServerLogPath);
        OpenErrorLogButton.Click += (_, _) => OpenTextFile(Settings.ErrorLogPath);

        CancelCreateButton.Click += (_, _) => ShowMain();
        ConfirmCreateButton.Click += async (_, _) => await CreateProfileAsync();

        OpenConfigButton.Click += (_, _) => OpenTextFile(Settings.FilePath);
        BrowseGamePathButton.Click += async (_, _) => await BrowseGamePathAsync();
        CancelSettingsButton.Click += (_, _) => LeaveSettings();
        SaveSettingsButton.Click += async (_, _) => await SaveSettingsAsync();

        UpdateAccount();
        SetServerState(ServerState.Connecting);

        Opened += async (_, _) =>
        {
            Log.Info("窗口已打开，开始初始化");
            try { await InitAsync(); }
            catch (Exception ex) { Log.Error("Opened 未捕获异常", ex); }
        };
    }

    // ---------------------------------------------------------------- 启动 / 关闭

    /// <summary>窗口关闭前调用：按设置收掉我们拉起的服务端。</summary>
    public void OnClosingCleanup()
    {
        if (_closing) return;
        _closing = true;

        _initCts?.Cancel();
        _api?.Dispose();

        if (_settings.StopServerOnExit && !_gameRunning)
        {
            if (_server.StartedByUs) Log.Info("关闭启动器：停止由启动器拉起的服务端");
            _server.Stop();
        }
        else if (_server.StartedByUs)
        {
            Log.Info("关闭启动器：保留服务端运行（游戏仍在运行或设置要求保留）");
        }
    }

    private async Task InitAsync()
    {
        if (_closing) return;

        _ready = false;
        UpdatePlayButton();

        var gamePath = _settings.ResolveGamePath();
        GameVersionText.Text = GameService.GetGameVersion(gamePath) ?? Loc.T("gameNotFound");
        ServerStatusText.Text = $"{Loc.T("local")} ({_settings.ServerAddress})";

        // 5.0 BE 是 Tushonka 整合包，玩家手里的正版可能装在别处、注册表里查不到，
        // 所以正版校验只做提示、不再拦路（4.1 时代是直接拒绝启动）。
        if (!_settings.SkipLicenseCheck && !GameService.HasLegalCopy())
            Log.Warn("未在注册表里找到正版 EFT 的卸载项，继续启动（仅提示，不拦截）");

        SetServerState(ServerState.Connecting);
        ShowLoading(Loc.T("connectingTitle"));

        _initCts?.Cancel();
        _initCts?.Dispose();
        var cts = new CancellationTokenSource();
        _initCts = cts;

        try
        {
            _api?.Dispose();
            _api = new SptApi(_settings.ServerAddress);

            var progress = new Progress<string>(line => LoadingDetail.Text = line);
            await _server.EnsureRunningAsync(_api, _settings.ResolveServerExe(), progress, cts.Token);

            LoadingTitle.Text = Loc.T("loadingProfiles");
            await RefreshAsync(cts.Token);

            if (_closing) return;

            _ready = true;
            SelectedProfileName.Text = _current?.DisplayName ?? Loc.T("noProfile");
            SelectedProfileMeta.Text = _current?.Subtitle ?? "";
            ShowOnlineState();
            Log.Info($"初始化完成：服务端 {_serverVersion} / EFT {_eftVersion} / 账号 {_profiles.Count} 个 / hideProfiles={_api.HideProfiles}");
            SetServerState(ServerState.Online);
            if (!_api.HideProfiles && _profiles.Count == 0) ShowCreatePanel();
            else ShowMain();
        }
        catch (OperationCanceledException)
        {
            // 用户在加载过程中关了窗口
        }
        catch (Exception ex)
        {
            if (_closing) return;
            Log.Error("初始化失败", ex);
            SetServerState(ServerState.Offline);
            ShowError(ex.Message);
        }
    }

    private async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_api is null) return;

        // 5.0：/version 给 SPT 版本，/eft-version 给兼容的 EFT 版本。
        // eft-version 已经单独存进 _eftVersion 用于版本校验，这里不再拼到显示文本里
        // （它和上一行「游戏版本」是同一个值，重复显示只会把文字挤到截断）。
        _serverVersion = await _api.GetVersionAsync(ct);
        _eftVersion = await _api.GetEftVersionAsync(ct);
        SptVersionText.Text = string.IsNullOrWhiteSpace(_serverVersion) ? "—" : _serverVersion;

        _editions = await _api.GetTypesAsync(ct);

        var wanted = _current?.Username ?? _settings.LastProfile;
        var list = await _api.GetProfilesAsync(ct);

        _suppressSelection = true;
        _profiles.Clear();
        foreach (var p in list) _profiles.Add(p);
        _suppressSelection = false;

        HiddenLoginPanel.IsVisible = _api.HideProfiles;
        if (!_api.HideProfiles && _current is null)
            SelectProfile(_profiles.FirstOrDefault(p => p.Username == wanted) ?? _profiles.FirstOrDefault(), save: false);

        UpdateStatusLine();
        UpdatePlayButton();
    }

    /// <summary>把所有"会拦住进游戏"的问题拼成一条状态提示。</summary>
    private void UpdateStatusLine()
    {
        var gamePath = _settings.ResolveGamePath();

        var status = GameService.CheckVersionMismatch(gamePath, _serverVersion, _settings.ClientCoreDll);
        if (status is null)
        {
            var gameVersion = GameService.GetGameVersion(gamePath);
            if (!GameService.GameMatchesServer(gameVersion, _eftVersion))
                status = Loc.F("errGameVersionMismatch", _eftVersion, gameVersion);
        }

        SetStatus(status);
    }

    private async Task RefreshSafeAsync()
    {
        if (!_ready)
        {
            await InitAsync();
            return;
        }

        try
        {
            await RefreshAsync();
            SetServerState(ServerState.Online);
        }
        catch (Exception ex)
        {
            SetServerState(ServerState.Offline);
            SetStatus(Loc.F("errRefresh", ex.Message));
        }
    }

    // ---------------------------------------------------------------- 账号 / 菜单

    private void OnProfileMenuSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;

        if (ProfileMenuList.SelectedItem is MiniProfile p && p != _current)
        {
            SelectProfile(p, save: true);
            AccountButton.Flyout?.Hide();
        }
    }

    private void SelectProfile(MiniProfile? profile, bool save)
    {
        _current = profile;

        _suppressSelection = true;
        ProfileMenuList.SelectedItem = profile;
        _suppressSelection = false;

        if (save && profile is not null)
        {
            _settings.LastProfile = profile.Username;
            _settings.Save();
        }

        SelectedProfileName.Text = profile?.DisplayName ?? Loc.T("noProfile");
        SelectedProfileMeta.Text = profile?.Subtitle ?? "";
        UpdateAccount();
        UpdatePlayButton();
    }

    private void UpdateAccount()
    {
        AccountName.Text = _current?.DisplayName ?? Loc.T("noProfile");
        AvatarText.Text = _current?.Initial ?? "?";

        // 正版启动器底部有「游戏版」一行，这里跟当前选中的账号走
        GameEditionText.Text = string.IsNullOrWhiteSpace(_current?.Edition) ? "—" : _current!.Edition;
    }

    private void SetServerState(ServerState state)
    {
        _serverState = state;
        (StatusDot.Fill, StatusLabel.Text) = state switch
        {
            ServerState.Online => (new SolidColorBrush(Color.Parse("#5FCB4A")), Loc.T("online")),
            ServerState.Connecting => (new SolidColorBrush(Color.Parse("#E0B23A")), Loc.T("connecting")),
            _ => (new SolidColorBrush(Color.Parse("#D2462F")), Loc.T("offline")),
        };
    }

    private void OnMenuCreate(object? sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();
        ShowCreatePanel();
    }

    private void OnMenuSettings(object? sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();
        ShowSettingsPanel();
    }

    private void OnMenuClose(object? sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();
        ExitApp();
    }

    /// <summary>5.0 隐身模式：用登录名进入。</summary>
    private async void OnHiddenLogin(object? sender, RoutedEventArgs e)
    {
        if (_api is null) return;

        var username = HiddenLoginBox.Text?.Trim() ?? "";
        if (username.Length < 1)
        {
            SetStatus(Loc.T("errLoginMissing"));
            return;
        }

        try
        {
            var profile = await _api.GetProfileAsync(username);
            _settings.LastProfile = profile.Username;
            _settings.Save();
            SelectProfile(profile, save: false);
            HiddenLoginBox.Text = "";
            AccountButton.Flyout?.Hide();
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    // ---------------------------------------------------------------- 删档

    private async void OnMenuWipe(object? sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();

        if (_api is null || _current is null)
        {
            SetStatus(Loc.T("errNoProfileSelected"));
            return;
        }

        var confirmed = await ConfirmDialogAsync(
            Loc.T("confirmWipeTitle"),
            Loc.F("confirmWipe", _current.DisplayName));

        if (!confirmed) return;

        try
        {
            // 服务端删档不返回结果体（成功=200+空），只能重拉档案复核 IsWiped
            await _api.WipeAsync(_current.Username, _current.Edition ?? "Standard");

            var after = await _api.GetProfileAsync(_current.Username);
            if (after is null || !after.Wipe)
            {
                SetStatus(Loc.T("errWipeFailed"));
                return;
            }

            await RefreshAsync();
            SetStatus(null);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private Task<bool> ConfirmDialogAsync(string title, string body)
    {
        var tcs = new TaskCompletionSource<bool>();

        var yes = new Button { Content = Loc.T("wipeProfile"), Classes = { "side", "danger" }, Width = 150 };
        var no = new Button { Content = Loc.T("cancel"), Classes = { "side" }, Width = 150 };

        var panel = new StackPanel { Spacing = 16, Width = 460 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#E8E6DD")) });
        panel.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#D9D7CF")) });
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        row.Children.Add(no);
        row.Children.Add(yes);
        panel.Children.Add(row);

        var dialog = new Window
        {
            Title = title,
            Content = new Border
            {
                Padding = new Avalonia.Thickness(28),
                Background = new SolidColorBrush(Color.Parse("#151718")),
                Child = panel,
            },
            Width = 540,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#151718")),
        };

        yes.Click += (_, _) => { tcs.TrySetResult(true); dialog.Close(); };
        no.Click += (_, _) => { tcs.TrySetResult(false); dialog.Close(); };
        dialog.Closed += (_, _) => tcs.TrySetResult(false);

        _ = dialog.ShowDialog(this);
        return tcs.Task;
    }

    // ---------------------------------------------------------------- 进游戏

    private async Task PlayAsync()
    {
        if (!_ready || _busy || _api is null) return;

        if (_current is not { } profile)
        {
            SetStatus(Loc.T("errNoProfileSelected"));
            return;
        }

        _busy = true;
        UpdatePlayButton();

        try
        {
            if (profile.Invalid)
                throw new InvalidOperationException(Loc.T("errProfileBroken"));

            var gamePath = _settings.ResolveGamePath();

            var mismatch = GameService.CheckVersionMismatch(gamePath, _serverVersion, _settings.ClientCoreDll);
            if (mismatch is not null) throw new InvalidOperationException(mismatch);

            var gameVersion = GameService.GetGameVersion(gamePath);
            if (!GameService.GameMatchesServer(gameVersion, _eftVersion))
                throw new InvalidOperationException(Loc.F("errGameVersionMismatch", _eftVersion, gameVersion));

            if (!await _api.LoginAsync(profile.Username))
                throw new InvalidOperationException(Loc.T("errLoginFailed"));

            var fresh = await _api.GetProfileAsync(profile.Username);

            _settings.LastProfile = profile.Username;
            _settings.Save();

            GameService.Launch(gamePath, fresh.ProfileId, _settings.ServerAddress);
            SetStatus(null);

            _gameRunning = true;
            UpdatePlayButton();
            if (_settings.MinimizeOnLaunch) WindowState = WindowState.Minimized;

            await GameService.WaitForExitAsync(TimeSpan.FromSeconds(12), _initCts?.Token ?? default);

            _gameRunning = false;
            _busy = false;
            UpdatePlayButton();

            if (_closing) return;

            WindowState = WindowState.Normal;
            Activate();
            await RefreshSafeAsync();
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception ex)
        {
            Log.Error("启动游戏失败", ex);
            SetStatus(ex.Message);
        }
        finally
        {
            _gameRunning = false;
            _busy = false;
            UpdatePlayButton();
        }
    }

    // ---------------------------------------------------------------- 新建账号

    private void ShowCreatePanel()
    {
        if (!_ready) return;

        UsernameBox.Text = "";
        CreateError.IsVisible = false;
        EditionBox.ItemsSource = _editions.Keys.ToList();
        EditionBox.SelectedItem =
            _editions.Keys.FirstOrDefault(k => k.Contains("Standard", StringComparison.OrdinalIgnoreCase))
            ?? _editions.Keys.FirstOrDefault();

        HideOverlays();
        ModalBackdrop.IsVisible = true;
        CreatePanel.IsVisible = true;
        UsernameBox.Focus();
    }

    private void OnEditionChanged(object? sender, SelectionChangedEventArgs e)
    {
        EditionDescription.Text = EditionBox.SelectedItem is string key && _editions.TryGetValue(key, out var desc)
            ? desc
            : "";
    }

    private async Task CreateProfileAsync()
    {
        if (_api is null) return;

        var username = UsernameBox.Text?.Trim() ?? "";
        if (username.Length < 3) { ShowCreateError(Loc.T("errLoginShort")); return; }
        if (EditionBox.SelectedItem is not string edition) { ShowCreateError(Loc.T("errPickEdition")); return; }

        if (_profiles.Any(p => p.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
        {
            ShowCreateError(Loc.T("errProfileExists"));
            return;
        }

        ConfirmCreateButton.IsEnabled = false;
        try
        {
            var result = await _api.RegisterAsync(username, edition);
            if (!result.Response)
            {
                ShowCreateError(Loc.T("errRegisterFailed"));
                return;
            }

            _settings.LastProfile = username;
            _settings.Save();
            _current = null;
            await RefreshAsync();
            ShowMain();
        }
        catch (Exception ex)
        {
            ShowCreateError(ex.Message);
        }
        finally
        {
            ConfirmCreateButton.IsEnabled = true;
        }
    }

    private void ShowCreateError(string text)
    {
        CreateError.Text = text;
        CreateError.IsVisible = true;
    }
    // ---------------------------------------------------------------- 设置

    /// <summary>让用户自己挑游戏目录；不做任何自动扫描，选完立刻校验并回填。</summary>
    private async Task BrowseGamePathAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Loc.T("gamePath"),
                AllowMultiple = false,
            });

            var picked = folders.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(picked)) return;

            // 选到子目录（如 SPT_Runtime、BepInEx）时，向上找一层含 EscapeFromTarkov.exe 的
            var dir = new DirectoryInfo(picked);
            for (var i = 0; i < 3 && dir is not null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "EscapeFromTarkov.exe")))
                {
                    GamePathBox.Text = dir.FullName;
                    return;
                }
            }

            // 没找到标志文件也照样填进去，让用户自己决定（后面自检会标红）
            GamePathBox.Text = picked;
        }
        catch (Exception ex)
        {
            Log.Warn($"选择游戏目录失败：{ex.Message}");
        }
    }

    private void ShowSettingsPanel()
    {
        LanguageBox.ItemsSource = Loc.Languages.Select(l => l.Name).ToList();
        LanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(Loc.Languages, l => l.Code == Loc.Language));
        FillThemeBox();

        ServerAddressBox.Text = _settings.ServerAddress;
        GamePathBox.Text = _settings.GamePath ?? "";
        MinimizeBox.IsChecked = _settings.MinimizeOnLaunch;
        StopServerBox.IsChecked = _settings.StopServerOnExit;
        ForgeCardBox.IsChecked = _settings.ShowForgeCard;
        ProfileCardBox.IsChecked = _settings.ShowProfileCard;
        GithubCardBox.IsChecked = _settings.ShowGithubCard;

        HideOverlays();
        ModalBackdrop.IsVisible = true;
        SettingsPanel.IsVisible = true;
    }

    private async Task SaveSettingsAsync()
    {
        var language = Loc.Languages[Math.Max(0, LanguageBox.SelectedIndex)].Code;
        var address = string.IsNullOrWhiteSpace(ServerAddressBox.Text)
            ? Settings.DefaultServerAddress
            : ServerAddressBox.Text.Trim();
        var gamePath = string.IsNullOrWhiteSpace(GamePathBox.Text) ? null : GamePathBox.Text.Trim();

        var languageChanged = language != Loc.Language;
        var addressChanged = SptHttp.Normalize(address) != SptHttp.Normalize(_settings.ServerAddress);
        var theme = AppTheme.Codes[Math.Max(0, ThemeBox.SelectedIndex)];

        _settings.Theme = theme;
        if (theme != AppTheme.Current) AppTheme.Apply(theme);

        _settings.Language = language;
        _settings.ServerAddress = address;
        _settings.GamePath = gamePath;
        _settings.MinimizeOnLaunch = MinimizeBox.IsChecked == true;
        _settings.StopServerOnExit = StopServerBox.IsChecked == true;
        _settings.ShowForgeCard = ForgeCardBox.IsChecked == true;
        _settings.ShowProfileCard = ProfileCardBox.IsChecked == true;
        _settings.ShowGithubCard = GithubCardBox.IsChecked == true;
        _settings.Save();

        if (languageChanged)
        {
            Loc.Apply(language);
            RefreshLocalizedTexts();
        }


        if (addressChanged || !_ready)
        {
            await InitAsync();
            return;
        }

        GameVersionText.Text = GameService.GetGameVersion(_settings.ResolveGamePath()) ?? Loc.T("gameNotFound");
        UpdateStatusLine();
        ShowMain();
    }

    private void FillThemeBox()
    {
        ThemeBox.ItemsSource = AppTheme.Codes
            .Select(c => Loc.T("theme" + char.ToUpperInvariant(c[0]) + c[1..]))
            .ToList();
        ThemeBox.SelectedIndex = Math.Max(0, Array.IndexOf(AppTheme.Codes, AppTheme.Current));
    }

    private void LeaveSettings()
    {
        if (_ready) ShowMain();
        else ShowError(_lastError ?? "");
    }

    /// <summary>代码里设置的文案，切语言后需要手动刷新一遍。</summary>
    private void RefreshLocalizedTexts()
    {
        Title = "SPT Live Launcher (5.0 BE)";
        SetServerState(_serverState);
        UpdateAccount();
        UpdatePlayButton();
        RefreshCardVisibility();
        ForgeCardTitle.Text = Loc.T("forgeCard");
        ForgeCardHint.Text = Loc.T("forgeCardHint");
        ProfileCardTitle.Text = Loc.T("profileCard");
        ProfileCardHint.Text = Loc.T("profileCardHint");
        GithubCardTitle.Text = Loc.T("githubCard");
        GithubCardHint.Text = Loc.T("githubCardHint");
        OpenErrorLogButton.Content = Loc.T("openErrorLog");
        ServerStatusText.Text = $"{Loc.T("local")} ({_settings.ServerAddress})";
        FillThemeBox();

        _suppressSelection = true;
        ProfileMenuList.ItemsSource = null;
        ProfileMenuList.ItemsSource = _profiles;
        ProfileMenuList.SelectedItem = _current;
        _suppressSelection = false;

        if (_api?.HideProfiles == true) HiddenLoginPanel.IsVisible = true;
    }

    // ---------------------------------------------------------------- 界面状态

    private void HideOverlays()
    {
        LoadingPanel.IsVisible = ErrorPanel.IsVisible = CreatePanel.IsVisible = SettingsPanel.IsVisible = false;
        OnlinePanel.IsVisible = false;
        ModalBackdrop.IsVisible = false;
    }

    private void ShowLoading(string title)
    {
        HideOverlays();
        LoadingTitle.Text = title;
        LoadingDetail.Text = "";
        LoadingPanel.IsVisible = true;
    }

    private void ShowError(string text)
    {
        HideOverlays();
        _lastError = text;
        ErrorText.Text = text;
        ModalBackdrop.IsVisible = true;
        ErrorPanel.IsVisible = true;
        UpdatePlayButton();
        Log.ErrorToUser(text);
    }

    private void ShowMain()
    {
        HideOverlays();
        ShowOnlineState();
        UpdatePlayButton();
    }

    /// <summary>在线态的主区域：显示当前账号大字 + 状态行（4.1 的界面在这里是空白，只有底部信息条）。</summary>
    private void ShowOnlineState()
    {
        OnlinePanel.IsVisible = true;
        RefreshCardVisibility();
        UpdatePlayButton();
    }

    /// <summary>首页三张占位卡片的开关。</summary>
    private void RefreshCardVisibility()
    {
        ForgeCard.IsVisible = _settings.ShowForgeCard;
        ProfileCard.IsVisible = _settings.ShowProfileCard;
        GithubCard.IsVisible = _settings.ShowGithubCard;
    }

    private void SetStatus(string? text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = !string.IsNullOrEmpty(text);
    }

    private void UpdatePlayButton()
    {
        // 按钮内容在 XAML 里是「士兵剪影 + PlayLabel」的 Grid，不能再覆盖 Content，
        // 否则剪影会被冲掉；只更新标签文字即可。
        PlayLabel.Text = Loc.T(_gameRunning ? "inGame" : "play");
        PlayButton.IsEnabled = _ready && !_busy && _current is not null;
    }

    // ---------------------------------------------------------------- 图片与文件

    /// <summary>
    /// 背景图放在 exe 旁边即可替换（可选，没有就不显示）。
    /// logo 优先读 exe 旁边的同名文件；没有时回退到内嵌资源 assets/logo.png，保证单文件发布也有默认 logo。
    /// </summary>
    private void LoadCustomImages()
    {
        var background = TryLoadImage("background.jpg", "background.png", "background.webp");
        if (background is not null)
        {
            BackgroundImage.Source = background;
            BackgroundImage.IsVisible = BackgroundTint.IsVisible = BackgroundShade.IsVisible = true;
        }

        var logo = TryLoadImage("logo.png", "logo.webp") ?? LoadEmbeddedLogo();
        if (logo is not null)
        {
            LogoImage.Source = logo;
            LogoImage.IsVisible = true;
            LogoText.IsVisible = false;
            _hasCustomLogo = true;
        }
    }

    /// <summary>读程序集里内嵌的默认 logo（avares://），单文件发布时 exe 旁边没有图片也能显示。</summary>
    private static Bitmap? LoadEmbeddedLogo()
    {
        try
        {
            var uri = new Uri("avares://SPT.LiveLauncher/assets/logo.png");
            if (!AssetLoader.Exists(uri)) return null;
            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch { return null; }
    }

    private static Bitmap? TryLoadImage(params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(Settings.BaseDir, name);
            if (!File.Exists(path)) continue;
            try { return new Bitmap(path); }
            catch { /* 图片坏了就换下一张 */ }
        }

        return null;
    }

    /// <summary>
    /// json/log 用记事本显式打开：很多机器上 .json 被关联到了浏览器的下载之类，双击不打开。
    /// </summary>
    private void OpenTextFile(string path)
    {
        if (!File.Exists(path))
        {
            SetStatus(Loc.F("fileMissing", Path.GetFileName(path)));
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false })?.Dispose();
            else
                OpenPath(path);
        }
        catch
        {
            OpenPath(path);
        }
    }

    private static void OpenPath(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch
        {
            // 打不开就算了
        }
    }
}
