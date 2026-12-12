using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using HomefrontDedicatedServerPlus;
using Hfdsp.Sandbox;

sealed class BotAdminWindow : Form
{
    static readonly Color Muted = LauncherTheme.Muted;
    static readonly Dictionary<string, string> EnglishMaps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "fl-angelisland", "Angel Island" }, { "fl-crossroads", "Crossroads" }, { "fl-culdesac", "Cul-de-Sac" },
        { "fl-farm", "Farm" }, { "fl-harbor", "Green Zone" }, { "fl-lowlands", "Lowlands" }, { "fl-spillway", "Spillway" },
        { "fl-bridge", "Bridge" }, { "fl-bigbox", "Big Box" }, { "fl-borderlands", "Borderlands" },
        { "fl-alcatraz", "Alcatraz" }, { "fl-tdmspillway", "Waterway" }, { "fl-overpass", "Overpass" }, { "fl-suburb", "Suburb" }
    };
    readonly string launcherDirectory;
    string root;
    int QueryPort { get { return profile.ReadPort("iAdvertisePort", LocalServer.QueryPort); } }
    readonly TabControl tabs = LauncherTheme.Tabs(true);
    readonly Button folder = new LauncherButton();
    readonly Label folderPath = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    BotAdminProfile profile;
    readonly Timer timer = new Timer { Interval = 1500 };
    readonly Label state = new Label();
    readonly Label mapState = new Label();
    readonly Label current = new Label();
    readonly ToolStripStatusLabel notice = new ToolStripStatusLabel();
    readonly Button start = new LauncherButton();
    readonly Button stop = new LauncherButton();
    readonly Button refresh = new LauncherButton();
    readonly Button kick = new LauncherButton();
    readonly Button ban = new LauncherButton();
    readonly Button unban = new LauncherButton();
    readonly Button kill = new LauncherButton();
    readonly Button swap = new LauncherButton();
    readonly Button forceSwap = new LauncherButton();
    readonly Button spectate = new LauncherButton();
    readonly Button mute = new LauncherButton();
    readonly Button unmute = new LauncherButton();
    readonly Button restart = new LauncherButton();
    readonly Button restartOnMaps = new LauncherButton();
    readonly Button balanceNow = new LauncherButton();
    readonly Button forceBalance = new LauncherButton();
    readonly CheckBox serverBalance = new LauncherCheckBox { Text = "Автобаланс сервера", AutoSize = true };
    readonly CheckBox activeBalance = new LauncherCheckBox { Text = "Автобаланс через панель", AutoSize = true };
    readonly Button nextMap = new LauncherButton();
    readonly Button restartServer = new LauncherButton();
    readonly Button addBots = new LauncherButton();
    readonly Button addKorea = new LauncherButton();
    readonly Button addUsa = new LauncherButton();
    readonly Button removeBot = new LauncherButton();
    readonly Button removeBots = new LauncherButton();
    readonly Button send = new LauncherButton();
    readonly Button saveSettings = new LauncherButton();
    readonly Button createProfile = new LauncherButton();
    readonly Button loadProfile = new LauncherButton();
    readonly Button deleteProfile = new LauncherButton();
    readonly ComboBox profiles = new LauncherComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    readonly Dictionary<string, Control> settingFields = new Dictionary<string, Control>();
    readonly Dictionary<string, Tuple<decimal, decimal, bool>> numericSettings =
        new Dictionary<string, Tuple<decimal, decimal, bool>>();
    readonly Button saveRotation = new LauncherButton();
    readonly Button connectRcon = new LauncherButton();
    readonly Button disconnectRcon = new LauncherButton();
    readonly TextBox rconAddress = new TextBox { Width = 108, Text = "127.0.0.1", AccessibleName = "Адрес удалённого RCON" };
    readonly TextBox rconPort = new TextBox { Width = 57, Text = "27012", AccessibleName = "Порт удалённого RCON" };
    readonly TextBox rconPassword = new TextBox { Width = 118, UseSystemPasswordChar = true, AccessibleName = "Пароль удалённого RCON" };
    readonly Button finishByScore = new LauncherButton();
    readonly Button koreaWin = new LauncherButton();
    readonly Button usaWin = new LauncherButton();
    readonly Button draw = new LauncherButton();
    readonly ListView players = Grid("Игрок", "Команда", "Клан", "Пинг", "Уб.", "См.", "ТК");
    readonly ListView banned = Grid("Чёрный список");
    readonly ListView bots = Grid("Бот", "Команда", "Состояние");
    readonly ComboBox mapChoices = new LauncherComboBox();
    readonly ComboBox mapMode = new LauncherComboBox();
    readonly ListBox rotation = new LauncherListBox();
    MapOption[] installedMaps = new MapOption[0];
    readonly TextBox command = new TextBox();
    readonly TextBox serverName = new TextBox();
    readonly TextBox gamePassword = new TextBox { UseSystemPasswordChar = true };
    readonly TextBox adminPassword = new TextBox { UseSystemPasswordChar = true };
    readonly NumericUpDown slots = new NumericUpDown { Minimum = 1, Maximum = 32, Width = 75 };
    readonly NumericUpDown botCount = new NumericUpDown { Minimum = 1, Maximum = 16, Value = 4, Width = 64 };
    readonly NumericUpDown initialBots = new NumericUpDown { Minimum = 0, Maximum = 16, Width = 64 };
    readonly RichTextBox log = LogBox();
    readonly List<string> journal = new List<string>();
    readonly List<string> rconBacklog = new List<string>();
    readonly Dictionary<string, string[]> knownPlayers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string[]> rconPlayers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> rosterSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> bannedPlayers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> playerPings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> teamKills = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> queuedPlayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> botPawns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Dictionary<string, object>> lastBots = new List<Dictionary<string, object>>();
    BotRcon rcon;
    IPEndPoint remote;
    string remotePassword;
    string nativeMap;
    Process ownedServer;
    NamespaceBox localSandbox;
    string botPipe;
    DateTime starting;
    bool busy;
    bool pendingAction;
    bool rconReady;
    bool sdkReady;
    bool detected;
    bool updatingChecks;
    bool activeBalanceEnabled;
    bool roundAvailable;
    bool restartAvailable;
    bool connectionIssue;
    bool loadingSettings;
    int rosterPoll;
    int pendingBots;
    string noticeSource;
    StatusSnapshot lastSnapshot = new StatusSnapshot();

    static string T(string text) { return LauncherText.T(text); }

    internal BotAdminWindow(ServerInstallation installation, string launcherDirectory)
    {
        this.launcherDirectory = launcherDirectory;
        Text = "HFDSP Launcher";
        Font = LauncherTheme.BodyFont;
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(900, 590);
        ClientSize = new Size(1040, 715);
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 10), ColumnCount = 1, RowCount = 6
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 114));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        Controls.Add(layout);

        layout.Controls.Add(LauncherTheme.Artwork(LauncherTheme.LanguageSwitch(ChangeLanguage)));
        var flags = Bar();
        flags.BackColor = LauncherTheme.Panel;
        flags.Padding = new Padding(12, 0, 0, 0);
        state.Text = "Сервер остановлен";
        state.AutoSize = mapState.AutoSize = true;
        state.Font = new Font(Font, FontStyle.Bold);
        state.Margin = new Padding(3, 10, 20, 0);
        mapState.Margin = new Padding(0, 10, 15, 0);
        mapState.ForeColor = Muted;
        flags.Controls.Add(state);
        flags.Controls.Add(mapState);
        layout.Controls.Add(flags);

        Configure(folder, "Папка сервера…");
        var target = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        target.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        target.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        target.Controls.Add(folderPath, 0, 0);
        target.Controls.Add(folder, 1, 0);
        folder.Click += async (sender, e) =>
        {
            if (busy || pendingAction || detected || remote != null) return;
            timer.Stop();
            try
            {
                using (var picker = new InstallationPicker(launcherDirectory, root, false))
                {
                    if (picker.ShowDialog(this) != DialogResult.OK ||
                        !PortableLauncher.ConfirmDefaultProfile(picker.Selection, this)) return;
                    Save(() => ApplyInstallation(picker.Selection), "Папка сервера выбрана.");
                }
            }
            finally { timer.Start(); }
            await RefreshPanel();
        };
        layout.Controls.Add(target);
        folderPath.Margin = new Padding(6, 0, 8, 0);

        var actions = Bar();
        Configure(start, "Запустить", true);
        Configure(stop, "Остановить");
        Configure(refresh, "Обновить");
        var copyAddress = NewButton("Копировать адрес");
        var copyPassword = NewButton("Копировать пароль игры");
        actions.Controls.AddRange(new Control[] { start, stop, refresh, copyAddress, copyPassword });
        layout.Controls.Add(actions);
        start.Click += async (sender, e) => await Run(StartOwned);
        stop.Click += async (sender, e) => await Run(StopOwned);
        refresh.Click += async (sender, e) => await Run(() =>
        {
            if (rcon != null) Transmit("RETRIEVE BANLIST", true);
        });
        copyAddress.Click += (sender, e) => Copy(ServerAddress);
        copyPassword.Click += (sender, e) => Copy(() => profile.Read("GamePassword"));

        tabs.TabPages.Add(PlayersPage());
        tabs.TabPages.Add(BotsPage());
        tabs.TabPages.Add(MapsPage());
        tabs.TabPages.Add(SettingsPage());
        tabs.TabPages.Add(LogPage());
        layout.Controls.Add(tabs);

        var status = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false, Margin = Padding.Empty };
        SetNotice("Подключение к локальному серверу определяется автоматически.");
        status.Items.Add(notice);
        layout.Controls.Add(status);

        ApplyInstallation(installation);
        LauncherTheme.Apply(this);
        ChangeLanguage();
        UpdateButtons();
        timer.Tick += async (sender, e) => await RefreshPanel();
        Shown += async (sender, e) => { timer.Start(); await RefreshPanel(); };
        FormClosing += (sender, e) =>
        {
            if (busy || pendingAction)
            {
                SetNotice("Подождите завершения текущего запроса.");
                e.Cancel = true;
                return;
            }
            timer.Stop();
            try { StopOwned(); }
            catch (Exception error) { e.Cancel = true; Error(error); timer.Start(); }
            if (!e.Cancel) DisposeRcon();
        };
    }

    void ApplyInstallation(ServerInstallation installation)
    {
        const string fallback = BotAdminProfile.StockName;
        new Server(installation.Root).InitializeProfile("DedicatedProfile_" + fallback);
        var selectedProfile = BotAdminProfile.Selected(installation.Root, fallback);
        PortableLauncher.RememberInstallation(launcherDirectory, installation.Root);

        ResetConnection();
        root = installation.Root;
        profile = selectedProfile;
        folderPath.Text = root;
        ReloadProfileList();
        LoadProfile();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
        }
        base.Dispose(disposing);
    }

    TabPage PlayersPage()
    {
        Configure(kick, "Исключить игрока");
        Configure(ban, "Забанить");
        Configure(unban, "Разбанить");
        Configure(kill, "Убить");
        Configure(swap, "Сменить после смерти");
        Configure(forceSwap, "Сменить сразу");
        Configure(spectate, "Сделать наблюдателем");
        Configure(mute, "Мут");
        Configure(unmute, "Снять мут");
        Configure(restart, "Перезапустить матч");
        Configure(balanceNow, "Балансировать");
        Configure(forceBalance, "Форсировать очередь");
        kick.Click += async (sender, e) => await PlayerAction("kick");
        kill.Click += async (sender, e) => await PlayerAction("kill");
        forceSwap.Click += async (sender, e) => await PlayerAction("forceteamswitch");
        spectate.Click += async (sender, e) => await PlayerAction("makespectate");
        mute.Click += async (sender, e) => await PlayerAction("MuteChat");
        unmute.Click += async (sender, e) => await PlayerAction("UnMuteChat");
        ban.Click += async (sender, e) => await BanPlayer();
        unban.Click += async (sender, e) =>
        {
            if (banned.SelectedItems.Count == 1)
            {
                string id = (string)banned.SelectedItems[0].Tag;
                await Run(() => Transmit("admin unban " + Argument(id), true));
            }
        };
        swap.Click += async (sender, e) =>
        {
            string[] person = SelectedPlayer();
            if (person != null) await Run(() => QueuePlayer(person));
        };
        balanceNow.Click += async (sender, e) => await Run(QueueBalance);
        forceBalance.Click += async (sender, e) => await Run(ForceQueued);
        restart.Click += async (sender, e) => await RestartMatch();
        serverBalance.CheckedChanged += async (sender, e) =>
        {
            if (!updatingChecks) await SendRcon("admin SetAutoBalance \"" + (serverBalance.Checked ? "true" : "false") + "\"");
        };
        activeBalance.CheckedChanged += async (sender, e) =>
        {
            bool enabled = activeBalance.Checked;
            await Run(() =>
            {
                activeBalanceEnabled = enabled;
                if (!enabled) queuedPlayers.Clear();
                else QueueBalance();
            });
        };
        players.SelectedIndexChanged += (sender, e) => UpdateSelection();
        banned.SelectedIndexChanged += (sender, e) => UpdateSelection();
        int[] widths = { 175, 120, 76, 64, 51, 60, 42 };
        for (int i = 0; i < widths.Length; ++i) players.Columns[i].Width = widths[i];
        current.Dock = DockStyle.Fill;
        current.TextAlign = ContentAlignment.MiddleLeft;
        current.ForeColor = Muted;
        var page = new TabPage("Игроки");
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        var ops = Bar();
        ops.Controls.AddRange(new Control[] { kick, ban, kill, swap, forceSwap });
        layout.Controls.Add(ops);
        var moderation = Bar();
        moderation.Controls.AddRange(new Control[] { spectate, mute, unmute, restart, serverBalance });
        layout.Controls.Add(moderation);
        var tables = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        tables.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        tables.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        tables.Controls.Add(players);
        tables.Controls.Add(banned);
        layout.Controls.Add(tables);
        var more = Bar();
        more.WrapContents = true;
        more.Controls.AddRange(new Control[] { activeBalance, balanceNow, forceBalance, unban });
        layout.Controls.Add(more);
        layout.Controls.Add(current);
        page.Controls.Add(layout);
        return page;
    }

    TabPage BotsPage()
    {
        Configure(addBots, "Добавить автоматически", true);
        Configure(addKorea, "За Корею");
        Configure(addUsa, "За США");
        Configure(removeBot, "Удалить бота");
        Configure(removeBots, "Убрать всех");
        addBots.Click += async (sender, e) => await SendSdk("!bots add " + (int)botCount.Value);
        addKorea.Click += async (sender, e) => await SendSdk("!bots add " + (int)botCount.Value + " 0");
        addUsa.Click += async (sender, e) => await SendSdk("!bots add " + (int)botCount.Value + " 1");
        removeBot.Click += async (sender, e) =>
        {
            int? number = SelectedBotNumber();
            if (number.HasValue) await SendSdk("!bots remove " + number.Value);
        };
        removeBots.Click += async (sender, e) => await SendSdk("!bots kill");
        bots.SelectedIndexChanged += (sender, e) => UpdateSelection();
        return Page("Боты", bots, InlineLabel("Количество"), botCount, addBots, addKorea, addUsa, removeBot, removeBots);
    }

    int? SelectedBotNumber() { return bots.SelectedItems.Count == 1 ? bots.SelectedItems[0].Tag as int? : null; }

    TabPage MapsPage()
    {
        mapChoices.FormattingEnabled = rotation.FormattingEnabled = true;
        mapChoices.Format += FormatMap;
        rotation.Format += FormatMap;
        mapMode.DropDownStyle = ComboBoxStyle.DropDownList;
        mapMode.Width = 90;
        mapMode.Margin = new Padding(3, 6, 8, 3);
        mapChoices.DropDownStyle = ComboBoxStyle.DropDownList;
        mapChoices.Width = 190;
        mapChoices.Margin = new Padding(3, 6, 8, 3);
        rotation.Dock = DockStyle.Fill;
        rotation.IntegralHeight = false;
        var queue = NewButton("В ротацию");
        var up = NewButton("Выше");
        var down = NewButton("Ниже");
        var remove = NewButton("Убрать");
        Configure(saveRotation, "Сохранить ротацию");
        Configure(restartServer, "Перезапустить сервер");
        Configure(nextMap, "Следующая по ротации", true);
        Configure(finishByScore, "Завершить по счёту");
        Configure(restartOnMaps, "Перезапустить матч");
        Configure(koreaWin, "Победа Кореи");
        Configure(usaWin, "Победа США");
        Configure(draw, "Ничья");
        finishByScore.Click += async (sender, e) => await MatchCommand("score");
        koreaWin.Click += async (sender, e) => await MatchCommand("korea");
        usaWin.Click += async (sender, e) => await MatchCommand("usa");
        draw.Click += async (sender, e) => await MatchCommand("draw");
        restartOnMaps.Click += async (sender, e) => await RestartMatch();
        queue.Click += (sender, e) => { if (mapChoices.SelectedItem != null) rotation.Items.Add(mapChoices.SelectedItem); };
        up.Click += (sender, e) => MoveMap(-1);
        down.Click += (sender, e) => MoveMap(1);
        remove.Click += (sender, e) =>
        {
            int selected = rotation.SelectedIndex;
            if (selected < 0) return;
            rotation.Items.RemoveAt(selected);
            rotation.SelectedIndex = Math.Min(selected, rotation.Items.Count - 1);
        };
        saveRotation.Click += (sender, e) => Save(() => profile.SaveRotation(rotation.Items.Cast<MapOption>().Select(map => map.Code)), "Ротация сохранена. Она загрузится при следующем запуске.");
        restartServer.Click += async (sender, e) =>
        {
            if (LauncherTheme.Confirm(this, Text, T("Отключить всех игроков, удалить ботов и перезапустить сервер с текущим профилем?")))
                await Run(RestartOwned);
        };
        nextMap.Click += async (sender, e) => await SendRcon("admin NextMap");
        var page = Page("Карты", rotation, mapMode, mapChoices, queue, restartServer, nextMap);
        var layout = (TableLayoutPanel)page.Controls[0];
        layout.RowCount = 4;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        var controls = Bar();
        controls.Controls.AddRange(new Control[] { up, down, remove, saveRotation });
        layout.Controls.Add(controls, 0, 2);
        var outcomes = Bar();
        outcomes.Controls.AddRange(new Control[] { finishByScore, koreaWin, usaWin, draw, restartOnMaps });
        layout.Controls.Add(outcomes, 0, 3);
        return page;
    }

    TabPage SettingsPage()
    {
        var tabs = LauncherTheme.Tabs();
        var general = SettingsGroup(tabs, "Общие");
        AddSetting(general, "ServerName", "Название сервера", serverName);
        AddSetting(general, "Message", "Сообщение дня");
        AddSetting(general, "Banner", "Баннер");
        AddSetting(general, "DemoURL", "Адрес сайта для демо");
        ToggleSetting(general, "bInternet", "Интернет");
        ToggleSetting(general, "bDemoRec", "Записывать демо");
        AddSetting(general, "iMaxPlayers", "Максимум игроков", slots);
        AddSetting(general, "PrivateClanTag", "Тег клана для закрытых слотов");
        NumberSetting(general, "iPrivateConnections", "Закрытые слоты", 0, 32);
        AddSetting(general, "GamePassword", "Пароль игры", gamePassword);
        AddSetting(general, null, "Ботов при запуске", initialBots);

        var gameplay = SettingsGroup(tabs, "Игра");
        NumberSetting(gameplay, "iFLScoreLimit", "Лимит очков GC", 1, int.MaxValue);
        NumberSetting(gameplay, "iTDMScoreLimit", "Лимит очков TDM", 1, int.MaxValue);
        NumberSetting(gameplay, "iTimeLimit", "Лимит времени (−1 — без лимита)", -1, int.MaxValue);
        NumberSetting(gameplay, "iSpawnDelaySeconds", "Задержка возрождения, сек.", 0, int.MaxValue);
        NumberSetting(gameplay, "iInitialBP", "Начальные боевые очки", 0, int.MaxValue);
        NumberSetting(gameplay, "fBPScale", "Множитель боевых очков", 0, int.MaxValue, true);
        NumberSetting(gameplay, "iMaxIdleTime", "Максимальное время бездействия, сек.", -1, int.MaxValue);
        ToggleSetting(gameplay, "bSquadMapOnly", "Ограничить информацию на карте");
        ToggleSetting(gameplay, "bSquadNamesOnly", "Показывать только имена союзников");
        ToggleSetting(gameplay, "bIncreasedWeaponDamage", "Увеличить урон оружия");
        ToggleSetting(gameplay, "bIncreasedWeaponRecoil", "Усилить отдачу оружия");
        ToggleSetting(gameplay, "bReduceUI", "Сократить интерфейс");
        ToggleSetting(gameplay, "bManualReload", "Только ручная перезарядка");
        ToggleSetting(gameplay, "bDisableFollowCam", "Отключить камеру после смерти");
        ToggleSetting(gameplay, "bSquadSpawning", "Разрешить возрождение по отрядам");
        ToggleSetting(gameplay, "bDisable3PCamera", "Камера техники от первого лица");
        ToggleSetting(gameplay, "bReduceAbilities", "Снизить эффективность способностей");
        ToggleSetting(gameplay, "bForceAceHelis", "Только режим аса для вертолёта");
        ToggleSetting(gameplay, "bFriendlyFire", "Огонь по своим");
        ToggleSetting(gameplay, "bNoVehicles", "Играть без техники");
        ToggleSetting(gameplay, "bIncreaseFootstepVolume", "Сделать шаги громче");
        ToggleSetting(gameplay, "bEnableCheatDetection", "Включить штатное обнаружение читов");

        var admin = SettingsGroup(tabs, "Администрирование");
        AddSetting(admin, "AdminPassword", "Пароль администратора / RCON", adminPassword);
        NumberSetting(admin, "iAdvertisePort", "Порт опроса Steam", 1, 65535);
        NumberSetting(admin, "iSteamAuthorizePort", "Порт авторизации Steam", 0, 65535);
        NumberSetting(admin, "iRConPort1", "Порт RCON 1", 1, 65535);
        NumberSetting(admin, "iRConPort2", "Порт RCON 2", 1, 65535);
        AddSetting(admin, "IPAddress", "IPv4-адрес (0.0.0.0 — автоматически)");
        AddSetting(admin, "BanlistURL", "Адрес глобального списка блокировок");
        ToggleSetting(admin, "EnableHighPingKick", "Исключать игроков с высоким пингом");
        NumberSetting(admin, "HighPingKick", "Порог пинга, мс", 0, int.MaxValue);
        NumberSetting(admin, "TeamKillWarn", "Предупредить после убийств союзников", 0, int.MaxValue);
        NumberSetting(admin, "TeamKillKick", "Исключить после убийств союзников", 0, int.MaxValue);

        var votes = SettingsGroup(tabs, "Голосование");
        ToggleSetting(votes, "bEnableVoting", "Разрешить голосование");
        NumberSetting(votes, "iMaxVoteTime", "Длительность голосования, сек.", 0, int.MaxValue);
        NumberSetting(votes, "iMaxVoteRetryTime", "Пауза перед следующим голосованием, сек.", 0, int.MaxValue);
        NumberSetting(votes, "iMinPlayersToVote", "Минимум игроков для голосования", 0, 32);
        NumberSetting(votes, "fPercentForVotePass", "Процент голосов для принятия", 0, 100, true);

        Configure(saveSettings, "Сохранить настройки", true);
        Configure(createProfile, "Создать");
        Configure(loadProfile, "Загрузить");
        Configure(deleteProfile, "Удалить");
        saveSettings.Click += (sender, e) => Save(SaveProfileSettings, "Настройки сохранены.");
        createProfile.Click += (sender, e) => CreateProfile();
        loadProfile.Click += (sender, e) => Save(() => SelectProfile(new BotAdminProfile(root,
            Convert.ToString(profiles.SelectedItem))), "Профиль загружен.");
        deleteProfile.Click += (sender, e) => DeleteProfile();

        var footer = Bar();
        footer.Controls.AddRange(new Control[] { InlineLabel("Профиль"), profiles, createProfile, loadProfile, saveSettings, deleteProfile });
        var panel = PageLayout();
        panel.RowStyles.Clear();
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        panel.Controls.Add(tabs, 0, 0);
        panel.Controls.Add(footer, 0, 1);
        var page = new TabPage("Настройки") { Padding = new Padding(12) };
        page.Controls.Add(panel);
        return page;
    }

    static TableLayoutPanel SettingsGroup(TabControl tabs, string name)
    {
        var page = new TabPage(name) { AutoScroll = true };
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(10), GrowStyle = TableLayoutPanelGrowStyle.AddRows,
            BackColor = LauncherTheme.Panel };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 365));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.Controls.Add(table);
        tabs.TabPages.Add(page);
        return table;
    }

    void AddSetting(TableLayoutPanel table, string key, string title, Control field = null)
    {
        if (field == null) field = new TextBox();
        if (field is TextBox) field.Width = 280;
        if (key != null) settingFields.Add(key, field);
        field.Anchor = AnchorStyles.Left;
        var label = InlineLabel(title);
        label.Anchor = AnchorStyles.Left;
        int row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        table.Controls.Add(label, 0, row);
        table.Controls.Add(field, 1, row);
        field.AccessibleName = title;
    }

    void ToggleSetting(TableLayoutPanel table, string key, string title)
    {
        AddSetting(table, key, title, new LauncherCheckBox { AutoSize = true });
    }

    void NumberSetting(TableLayoutPanel table, string key, string title, decimal minimum, decimal maximum, bool fraction = false)
    {
        int digits = fraction ? 9 : Math.Min(9, maximum.ToString(CultureInfo.InvariantCulture).Length);
        var field = new LauncherInput { MaxLength = digits + (minimum < 0 ? 1 : 0) + (fraction ? 1 : 0) };
        string previous = "";
        field.TextChanged += (sender, e) =>
        {
            string value = field.Text.Replace(',', '.');
            decimal number;
            bool partial = value.Length == 0 || (minimum < 0 && value == "-") || (fraction && value == ".");
            bool valid = value.Count(char.IsDigit) <= digits && (partial ||
                decimal.TryParse(value, NumberStyles.AllowLeadingSign | (fraction ? NumberStyles.AllowDecimalPoint : NumberStyles.None),
                    CultureInfo.InvariantCulture, out number) &&
                number >= Math.Min(minimum, 0) && number <= maximum &&
                (minimum < 0 || !value.StartsWith("-", StringComparison.Ordinal)) &&
                !value.StartsWith("+", StringComparison.Ordinal));
            if (loadingSettings || valid) { previous = field.Text; return; }
            int cursor = Math.Max(0, field.SelectionStart - 1);
            field.Text = previous;
            field.SelectionStart = Math.Min(cursor, field.TextLength);
        };
        AddSetting(table, key, title, field);
        numericSettings.Add(key, Tuple.Create(minimum, maximum, fraction));
    }

    void SaveProfileSettings()
    {
        var values = new Dictionary<string, string>();
        foreach (var item in settingFields)
        {
            var check = item.Value as CheckBox;
            values[item.Key] = check != null ? check.Checked.ToString() : item.Value.Text.Trim();
        }
        values["iMaxPlayers"] = ((int)slots.Value).ToString(CultureInfo.InvariantCulture);
        foreach (var item in numericSettings)
        {
            string value = values[item.Key].Replace(',', '.');
            decimal number;
            var style = item.Value.Item3 ? NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign : NumberStyles.AllowLeadingSign;
            if (!decimal.TryParse(value, style, CultureInfo.InvariantCulture, out number) ||
                number < item.Value.Item1 || number > item.Value.Item2)
                throw new InvalidDataException(LauncherText.Format("Проверьте значение «{0}».", settingFields[item.Key].AccessibleName));
            values[item.Key] = number.ToString(CultureInfo.InvariantCulture);
        }
        IPAddress address;
        if (!IPAddress.TryParse(values["IPAddress"], out address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new InvalidDataException("Укажите IPv4-адрес или 0.0.0.0 для автоматического выбора.");
        if (int.Parse(values["iPrivateConnections"], CultureInfo.InvariantCulture) > slots.Value)
            throw new InvalidDataException("Закрытых слотов не может быть больше, чем всего слотов.");
        if (values["iRConPort1"] == values["iRConPort2"])
            throw new InvalidDataException("Укажите разные порты RCON 1 и RCON 2.");
        profile.SaveSettings(values);
        profile.StartupBots = (int)initialBots.Value;
        adminPassword.Text = profile.Read("AdminPassword");
        profile.Remember(root);
    }

    void ReloadProfileList()
    {
        profiles.Items.Clear();
        profiles.Items.AddRange(BotAdminProfile.Names(root).Cast<object>().ToArray());
        profiles.SelectedItem = profile.Name;
    }

    void SelectProfile(BotAdminProfile selected)
    {
        selected.Remember(root);
        profile = selected;
        ReloadProfileList();
        LoadProfile();
    }

    void CreateProfile()
    {
        using (var dialog = new Form { Text = "Создать профиль", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
            MinimizeBox = false, ClientSize = new Size(350, 124), StartPosition = FormStartPosition.CenterParent })
        {
            var field = new TextBox { Left = 18, Top = 39, Width = 310, MaxLength = 32 };
            var label = new Label { Left = 18, Top = 15, AutoSize = true, Text = "Имя нового профиля" };
            var ok = new LauncherButton { Left = 155, Top = 78, Text = "Создать", DialogResult = DialogResult.OK };
            var cancel = new LauncherButton { Left = 247, Top = 78, Text = "Отмена", DialogResult = DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[] { label, field, ok, cancel });
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            LauncherTheme.Apply(dialog);
            LauncherText.Apply(dialog);
            if (dialog.ShowDialog(this) == DialogResult.OK)
                Save(() => SelectProfile(profile.Create(root, field.Text.Trim())), "Профиль создан на основе сохранённых настроек.");
        }
    }

    void DeleteProfile()
    {
        if (!LauncherTheme.Confirm(this, Text, LauncherText.Format("Переместить профиль «{0}» в архив?", profile.Name))) return;
        Save(() =>
        {
            profile.Archive(root);
            SelectProfile(new BotAdminProfile(root, BotAdminProfile.StockName));
        }, "Профиль перемещён в Backups\\Profiles.");
    }

    TabPage LogPage()
    {
        Configure(connectRcon, "Подключить");
        Configure(disconnectRcon, "Отключить");
        var connection = Bar();
        connection.Controls.AddRange(new Control[] { InlineLabel("IP"), rconAddress, InlineLabel("Порт"), rconPort,
            InlineLabel("Пароль RCON"), rconPassword, connectRcon, disconnectRcon });
        connectRcon.Click += async (sender, e) =>
        {
            IPAddress address;
            int port;
            if (!IPAddress.TryParse(rconAddress.Text.Trim(), out address) ||
                address.AddressFamily != AddressFamily.InterNetwork || address.Equals(IPAddress.Any) ||
                !int.TryParse(rconPort.Text, out port) || port < 1 || port > 65535 || rconPassword.Text.Length == 0)
            {
                SetNotice("Для подключения укажите IPv4, порт и пароль RCON.");
                return;
            }
            string password = rconPassword.Text;
            await Run(() =>
            {
                ResetConnection();
                remote = new IPEndPoint(address, port);
                remotePassword = password;
            });
        };
        disconnectRcon.Click += async (sender, e) => await Run(() =>
        {
            remote = null;
            remotePassword = null;
            ResetConnection();
        });
        command.Dock = DockStyle.Fill;
        command.MaxLength = 512;
        Configure(send, "Отправить RCON", true);
        send.Click += async (sender, e) => await SubmitCommand();
        command.KeyDown += async (sender, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = e.Handled = true;
            await SubmitCommand();
        };
        var entry = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
        entry.Controls.Add(command);
        entry.Controls.Add(send);
        var page = new TabPage("Журнал и RCON");
        var layout = PageLayout();
        layout.RowStyles.Clear();
        layout.RowCount = 3;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        layout.Controls.Add(connection, 0, 0);
        layout.Controls.Add(log, 0, 1);
        layout.Controls.Add(entry, 0, 2);
        page.Controls.Add(layout);
        return page;
    }

    void LoadProfile()
    {
        loadingSettings = true;
        try
        {
            var values = profile.Settings(settingFields.Keys);
            foreach (var item in settingFields)
            {
                var check = item.Value as CheckBox;
                if (check != null) check.Checked = values[item.Key].Equals("true", StringComparison.OrdinalIgnoreCase);
                else if (item.Value is TextBox) item.Value.Text = values[item.Key];
            }
            int count;
            slots.Value = int.TryParse(profile.Read("iMaxPlayers"), out count) && count >= 1 && count <= 32 ? count : 32;
            initialBots.Value = profile.StartupBots;
            installedMaps = profile.AvailableMaps();
            mapMode.Items.Clear();
            rotation.Items.Clear();
            foreach (string mode in installedMaps.Select(map => map.Mode).Distinct())
                mapMode.Items.Add(MapOption.ModeTitle(mode));
            if (mapMode.Items.Count > 0) mapMode.SelectedIndex = 0;
            foreach (string entry in profile.Rotation())
            {
                var match = installedMaps.FirstOrDefault(map => map.Code.Equals(entry, StringComparison.OrdinalIgnoreCase));
                rotation.Items.Add(match ?? new MapOption(entry, "", MapName(entry.Split('?')[0])));
            }
        }
        catch (Exception error) { Error(error); }
        finally { loadingSettings = false; }
    }

    void UpdateMapChoices()
    {
        string mode = Convert.ToString(mapMode.SelectedItem);
        mapChoices.Items.Clear();
        mapChoices.Items.AddRange(installedMaps.Where(map => MapOption.ModeTitle(map.Mode) == mode).Cast<object>().ToArray());
        if (mapChoices.Items.Count > 0) mapChoices.SelectedIndex = 0;
    }

    string MapName(string code)
    {
        if (string.IsNullOrEmpty(code)) return T("Карта —");
        int options = code.IndexOf('?');
        if (options >= 0) code = code.Substring(0, options);
        if (code.Equals("HFIntermissionLobby", StringComparison.OrdinalIgnoreCase)) return T("Лобби");
        var map = installedMaps.FirstOrDefault(option => option.Code.Split('?')[0].Equals(code, StringComparison.OrdinalIgnoreCase));
        if (map != null) return MapTitle(map);
        return code.StartsWith("fl-", StringComparison.OrdinalIgnoreCase) ? code.Substring(3).Replace('-', ' ') : code;
    }

    static string MapTitle(MapOption map)
    {
        bool stringReference = map.Title.StartsWith("<Strings:", StringComparison.OrdinalIgnoreCase);
        string english;
        if ((LauncherText.IsEnglish || stringReference) && EnglishMaps.TryGetValue(map.Code.Split('?')[0], out english))
            return english;
        return stringReference ? map.Code.Split('?')[0].Substring(3) : map.Title;
    }

    static void FormatMap(object sender, ListControlConvertEventArgs e)
    {
        var map = e.ListItem as MapOption;
        if (map != null)
            e.Value = map.Mode.Length == 0 ? MapTitle(map) : MapOption.ModeTitle(map.Mode) + "  ·  " + MapTitle(map);
    }

    void ChangeLanguage()
    {
        SuspendLayout();
        try
        {
            LauncherText.Apply(this);
            int choice = mapChoices.SelectedIndex;
            int queued = rotation.SelectedIndex;
            // Reformat list entries in place. The edited playlist stays intact.
            for (int i = 0; i < mapChoices.Items.Count; i++) mapChoices.Items[i] = mapChoices.Items[i];
            for (int i = 0; i < rotation.Items.Count; i++) rotation.Items[i] = rotation.Items[i];
            mapChoices.SelectedIndex = choice;
            rotation.SelectedIndex = queued;
            SetNotice(noticeSource);
            if (!busy) { DisplaySnapshot(lastSnapshot); UpdateButtons(); }
        }
        finally { ResumeLayout(true); }
    }

    void MoveMap(int direction)
    {
        int from = rotation.SelectedIndex, to = from + direction;
        if (from < 0 || to < 0 || to >= rotation.Items.Count) return;
        object item = rotation.Items[from];
        rotation.Items.RemoveAt(from);
        rotation.Items.Insert(to, item);
        rotation.SelectedIndex = to;
    }

    void StartOwned()
    {
        ownedServer = LocalServer.Start(launcherDirectory, root, profile, out localSandbox, out botPipe);
        starting = DateTime.UtcNow;
        detected = true;
        Record("Процесс сервера запущен.");
        if (botPipe == null) Record("Модуль болванчиков недоступен для этой сборки HFDedicated.exe.");
    }

    void StopOwned()
    {
        if (ownedServer == null) return;
        localSandbox.Dispose();
        if (!ownedServer.WaitForExit(5000)) throw new IOException("Локальный сервер ещё завершает работу.");
        localSandbox = null;
        ownedServer.Dispose();
        ownedServer = null;
        botPipe = null;
        pendingBots = 0;
    }

    void RestartOwned()
    {
        if (ownedServer == null || remote != null || rcon == null)
            throw new InvalidOperationException("Для перезапуска требуется подключение к локальному серверу.");

        int startupBots = profile.StartupBots;
        if (botPipe != null) CommandSdk("!bots kill");
        var kicked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timeout = Stopwatch.StartNew();
        while (true)
        {
            // Use a fresh list, including spectators and arrivals during shutdown.
            // SERVERAB is the ordered response following the final PLAYER packet.
            rconBacklog.AddRange(rcon.Read(80));
            rcon.Send("RETRIEVE PLAYERLIST");
            rcon.Send("RETRIEVE SERVERAB");
            var replies = rcon.Read(1200, "SERVERAB:");
            rconBacklog.AddRange(replies);
            bool complete = replies.Any(line => line.StartsWith("SERVERAB:", StringComparison.OrdinalIgnoreCase));
            var roster = replies.Select(BotRcon.PlayerFields).Where(fields => fields != null).ToArray();
            if (complete && roster.Length == 0) break;
            if (timeout.ElapsedMilliseconds >= 6000)
                throw new IOException("Сервер не подтвердил отключение всех игроков. Перезапуск отменён.");
            foreach (var member in roster)
            {
                string id = AccountId(member[0]);
                string target = id.Length == 0 ? member[3].Trim() : id;
                if (target.Length != 0 && kicked.Add(target))
                    Transmit("admin kick " + Argument(target));
            }
        }
        Record("Все игроки отключены. Перезапуск сервера…");
        StopOwned();
        ResetConnection();
        StartOwned();
        pendingBots = startupBots;
    }

    async Task SubmitCommand()
    {
        string line = command.Text.Trim();
        if (line.Length == 0 || line.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0 || !rconReady || pendingAction) return;
        command.Clear();
        await SendRcon(line);
    }

    async Task SendRcon(string line)
    {
        if (rcon == null) return;
        await Run(() => Transmit(line, true));
    }

    void Transmit(string line, bool collectReply = false)
    {
        if (rcon == null) throw new IOException("Подключение RCON закрыто.");
        try
        {
            rcon.Send(line);
            Record("RCON  ›  " + line);
            if (collectReply) rconBacklog.AddRange(rcon.Read(300));
        }
        catch { DisposeRcon(); throw; }
    }

    string[] SelectedPlayer()
    {
        return players.SelectedItems.Count == 1 ? players.SelectedItems[0].Tag as string[] : null;
    }

    static string AccountId(string value)
    {
        ulong id;
        return ulong.TryParse(value == null ? null : value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0
            ? id.ToString(CultureInfo.InvariantCulture) : "";
    }

    static string Key(string[] player) { return HasAccount(player) ? player[0] : player[3]; }
    static bool HasAccount(string[] player) { return player[0].Length != 0; }

    internal static string Argument(string value)
    {
        if (value == null || value.IndexOfAny(new[] { '"', '\\', '\r', '\n', '\0', ';', '|' }) >= 0)
            throw new InvalidDataException("Это значение нельзя передать штатной команде RCON.");
        return "\"" + value + "\"";
    }

    static bool BotNumber(string[] player, out int number)
    {
        number = 0;
        return !HasAccount(player) && player[3].StartsWith("Bot ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(player[3].Substring(4), out number) && number > 0;
    }

    async Task PlayerAction(string action)
    {
        string[] person = SelectedPlayer();
        if (person == null || (action == "makespectate" && IsSpectator(person[1]))) return;
        await Run(() =>
        {
            int number;
            if (action == "kill" && sdkReady && IsTrackedBot(person, out number))
                CommandSdk("!bots die " + number);
            else if (action == "forceteamswitch")
                SwitchPlayer(person, true);
            else if (action == "MuteChat" || action == "UnMuteChat")
            {
                // The original client passes chat names as the rest of the line.
                Argument(person[3]);
                Transmit("admin " + action + " " + person[3], true);
            }
            else
                Transmit("admin " + action + " " + Argument(Key(person)), true);
        });
    }

    async Task BanPlayer()
    {
        string[] person = SelectedPlayer();
        if (person == null || !HasAccount(person)) return;
        using (var dialog = new Form
        {
            Text = "Запретить вход",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ClientSize = new Size(420, 173),
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false
        })
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
            foreach (int height in new[] { 26, 30, 36, 41 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            dialog.Controls.Add(layout);
            layout.Controls.Add(InlineLabel(LauncherText.Format("Причина бана для {0}", person[3])));
            var reason = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Причина бана" };
            layout.Controls.Add(reason);
            var expiry = Bar();
            var expires = new LauncherCheckBox { Text = "До даты", AutoSize = true };
            var date = new LauncherInput { Width = 108, MaxLength = 10, Enabled = false, AccessibleName = "Срок бана",
                Text = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            expires.CheckedChanged += (sender, e) => date.Enabled = expires.Checked;
            expiry.Controls.AddRange(new Control[] { expires, date, InlineLabel("ГГГГ-ММ-ДД") });
            layout.Controls.Add(expiry);
            var actions = Bar();
            var accept = NewButton("Запретить вход");
            var cancel = NewButton("Отмена");
            string until = "";
            accept.Click += (sender, e) =>
            {
                DateTime day;
                if (expires.Checked && !DateTime.TryParseExact(date.Text, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                {
                    MessageBox.Show(dialog, T("Введите действительную дату в формате ГГГГ-ММ-ДД."), dialog.Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    date.Focus();
                    return;
                }
                until = expires.Checked ? date.Text : "";
                dialog.DialogResult = DialogResult.OK;
            };
            cancel.DialogResult = DialogResult.Cancel;
            dialog.AcceptButton = accept;
            dialog.CancelButton = cancel;
            actions.Controls.AddRange(new Control[] { accept, cancel, InlineLabel("Без даты — бессрочно") });
            layout.Controls.Add(actions);
            LauncherTheme.Apply(dialog);
            LauncherText.Apply(dialog);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            string explanation = reason.Text.Trim();
            await Run(() => Transmit("admin kickban " + Argument(person[0]) + " " + Argument("HFDSP") +
                " " + Argument(explanation) + " " + Argument(until), true));
        }
    }

    void QueuePlayer(string[] player)
    {
        if (player[1] != "0" && player[1] != "1") return;
        queuedPlayers.Add(Key(player));
        Record("После смерти сменит команду  " + player[3]);
    }

    void QueueBalance()
    {
        var first = knownPlayers.Values.Where(player => player[1] == "0").ToArray();
        var second = knownPlayers.Values.Where(player => player[1] == "1").ToArray();
        var larger = first.Length >= second.Length ? first : second;
        int needed = Math.Abs(first.Length - second.Length) / 2 -
            larger.Count(player => queuedPlayers.Contains(Key(player)));
        foreach (var player in larger.Where(player => !queuedPlayers.Contains(Key(player))).Take(Math.Max(0, needed)))
            QueuePlayer(player);
    }

    void ForceQueued()
    {
        foreach (string key in queuedPlayers.ToArray())
            CompleteSwitch(key);
    }

    void CompleteSwitch(string key)
    {
        string[] player;
        if (!queuedPlayers.Contains(key) || !knownPlayers.TryGetValue(key, out player)) return;
        SwitchPlayer(player);
        queuedPlayers.Remove(key);
    }

    void SwitchPlayer(string[] player, bool collectReply = false)
    {
        int number;
        if (sdkReady && IsTrackedBot(player, out number))
            CommandSdk("!bots switch " + number);
        else
            Transmit("admin forceteamswitch " + Argument(Key(player)), collectReply);
    }

    bool IsTrackedBot(string[] player, out int number)
    {
        return BotNumber(player, out number) && botPawns.ContainsKey(player[3]);
    }

    async Task SendSdk(string line) { await Run(() => CommandSdk(line)); }

    async Task RestartMatch()
    {
        if (!LauncherTheme.Confirm(this, Text, T("Начать матч заново на текущей карте?")))
            return;
        if (botPipe != null && remote == null) await MatchCommand("restart");
        else await SendRcon("admin ServerRestartGame");
    }

    async Task MatchCommand(string result)
    {
        await Run(() =>
        {
            var reply = RequestBots(new { id = 6, cmd = "bots.match", result = result });
            object accepted, response;
            if (reply == null || !reply.TryGetValue("ok", out accepted) || !Equals(accepted, true) ||
                !reply.TryGetValue("result", out response))
                throw new IOException("Сервер отклонил команду матча.");
            var status = response as Dictionary<string, object>;
            string message = Value(status, "message");
            Record(message);
            if (!Value(status, "success").Equals("True", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(message.Length == 0 ? "Команда матча недоступна." : message);
        });
    }

    void CommandSdk(string line)
    {
        foreach (object response in List(Bridge("command", line))) Record(Convert.ToString(response));
    }

    async Task Run(Action action)
    {
        if (pendingAction) return;
        pendingAction = true;
        while (busy) await Task.Delay(50);
        bool isStart = action == (Action)StartOwned;
        busy = true;
        UpdateButtons();
        try
        {
            if (isStart)
            {
                SetNotice("Подготовка копии сервера. Первый запуск может занять время.");
                if (rotation.Items.Count == 0) throw new InvalidOperationException("Добавьте хотя бы одну карту в ротацию.");
                SaveProfileSettings();
                profile.SaveRotation(rotation.Items.Cast<MapOption>().Select(map => map.Code));
                pendingBots = (int)initialBots.Value;
            }
            bool restarting = action == (Action)RestartOwned;
            if (restarting) SetNotice("Отключение игроков и перезапуск сервера…");
            await Task.Run(action);
            if (isStart || restarting)
            {
                connectionIssue = false;
                adminPassword.Text = profile.Read("AdminPassword");
                SetNotice("Сервер запускается…");
            }
            if (action == (Action)StopOwned) SetNotice("Сервер остановлен.");
        }
        catch (Exception error)
        {
            if (isStart) { pendingBots = 0; botPipe = null; }
            Error(error);
        }
        finally { busy = false; pendingAction = false; }
        await RefreshPanel();
    }

    async Task RefreshPanel()
    {
        if (busy || pendingAction) return;
        busy = true;
        try
        {
            StatusSnapshot snapshot = lastSnapshot = await Task.Run(() => Poll());
            DisplaySnapshot(snapshot);
            if (snapshot.Error != null)
            {
                connectionIssue = true;
                SetNotice(snapshot.Error);
            }
            else if (snapshot.Rcon && connectionIssue)
            {
                SetNotice("Связь с сервером восстановлена.");
                connectionIssue = false;
            }
            else if ((snapshot.Rcon || snapshot.Sdk || snapshot.Vac.HasValue) && noticeSource == "Сервер запускается…")
                SetNotice("Сервер готов.");
        }
        catch (Exception error) { Error(error); }
        finally { busy = false; UpdateButtons(); }
    }

    void DisplaySnapshot(StatusSnapshot snapshot)
    {
        bool ready = snapshot.Rcon || snapshot.Sdk || snapshot.Vac.HasValue;
        state.Text = T(remote != null ? "Удалённый сервер" : snapshot.Active ?
            (ready ? "Сервер запущен" : "Сервер запускается") : "Сервер остановлен");
        state.ForeColor = ready ? LauncherTheme.Online : snapshot.Active ? LauncherTheme.Text : Muted;
        mapState.Text = string.Join("   ·   ", new[]
        {
            MapName(snapshot.Map),
            T(snapshot.Rcon ? "RCON подключён" : snapshot.Active ? "RCON недоступен" : ""),
            remote != null ? remote.ToString() : ownedServer != null ?
                T(snapshot.Sdk ? "Боты подключены" : "Мод ботов недоступен") : "",
            snapshot.Vac.HasValue ? T(snapshot.Vac.Value ? "VAC включён" : "VAC выключен") : ""
        }.Where(text => text.Length != 0));
        current.Text = string.Join("   ·   ", new[]
        {
            LauncherText.Format("Участников: {0}", snapshot.Players.Count),
            snapshot.Balance == null ? "" : LauncherText.Format("Автобаланс сервера: {0}", T(snapshot.Balance == "true" ? "включён" : "выключен")),
            LauncherText.Format("В очереди замен: {0}", snapshot.Queued)
        }.Where(text => text.Length != 0));
        updatingChecks = true;
        try { if (snapshot.Balance != null) serverBalance.Checked = snapshot.Balance == "true"; }
        finally { updatingChecks = false; }
        roundAvailable = snapshot.Round;
        restartAvailable = snapshot.RestartAvailable;
        var displayed = snapshot.Players.Values.ToArray();
        SetRows(players, displayed.Select(fields => PlayerRow(fields, snapshot)), displayed.Cast<object>());
        SetRows(banned, snapshot.Bans.Select(pair => new[] { pair.Value }), snapshot.Bans.Keys.Cast<object>());
        SetRows(bots, snapshot.Bots.Select(bot => new[]
        {
            Value(bot, "name"), Team(Value(bot, "team")), T(Value(bot, "pawn").Length == 0 ? "Ожидает спавна" : "Болванчик")
        }), snapshot.Bots.Select(bot => bot["number"]));
        string journalText = string.Join(Environment.NewLine, journal.Select(line =>
            line.Substring(0, 10) + LauncherText.Message(line.Substring(10))));
        if (journalText != log.Text)
        {
            log.Text = journalText;
            log.SelectionStart = log.TextLength;
            log.ScrollToCaret();
        }
    }

    StatusSnapshot Poll()
    {
        var snapshot = new StatusSnapshot();
        if (ownedServer != null)
        {
            ownedServer.Refresh();
            if (ownedServer.HasExited || ownedServer.MainWindowTitle == "Already running")
            {
                snapshot.Error = ownedServer.HasExited ? "Процесс сервера завершился." : "HFDedicated обнаружил запущенную Homefront.";
                StopOwned();
                Record(snapshot.Error);
            }
        }
        detected = ownedServer != null || DetectLocalServer();
        snapshot.Active = detected || remote != null;
        if (!snapshot.Active)
        {
            ResetConnection();
            return snapshot;
        }

        snapshot.Map = nativeMap;
        var deaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (remote == null)
        {
            var status = Server.ReadStatus(LocalAddress(), QueryPort);
            if (status != null)
            {
                snapshot.Vac = status.Secure;
                snapshot.Map = status.Map;
                if (status.Secure && ownedServer != null)
                {
                    StopOwned();
                    ResetConnection();
                    snapshot.Active = detected = false;
                    snapshot.Error = "Сервер сообщил об активном VAC. Лаунчер остановил этот запуск.";
                    return snapshot;
                }
            }
        }
        try
        {
            if (rcon == null)
            {
                string password = remote != null ? remotePassword : profile.ReadRaw("AdminPassword");
                if (password.Length == 0)
                    throw new IOException("Пароль RCON пуст. Остановите сервер и запустите его из панели, чтобы создать пароль.");
                var endpoint = remote ?? new IPEndPoint(LocalAddress(), localSandbox != null ?
                    profile.ReadPort("iRConPort2", 27011) : profile.ReadPort("iRConPort1", 27010));
                rcon = new BotRcon(endpoint, password);
                bannedPlayers.Clear();
                rconBacklog.Clear();
                rcon.Send("RETRIEVE BANLIST");
                Record("RCON подключён.");
            }
            rcon.Send("PING", "CP");
            rcon.Send("RETRIEVE PLAYERLIST");
            rcon.Send("RETRIEVE SERVERAB");
            var messages = rconBacklog.Concat(rcon.Read(850, "SERVERAB:")).ToArray();
            rconBacklog.Clear();
            ReadRconBatch(messages, snapshot, deaths);
            snapshot.Rcon = rconReady = true;
        }
        catch (Exception error)
        {
            DisposeRcon();
            if (snapshot.Error == null) snapshot.Error = error.Message;
        }

        if (remote == null && botPipe != null) try
        {
            var status = (Dictionary<string, object>)Bridge("bots.status");
            snapshot.Bots.AddRange(List(status["bots"]).OfType<Dictionary<string, object>>());
            lastBots.Clear();
            lastBots.AddRange(snapshot.Bots);
            sdkReady = snapshot.Sdk = true;
            var match = status["round"] as Dictionary<string, object>;
            snapshot.Round = Value(match, "available").Equals("True", StringComparison.OrdinalIgnoreCase);
            snapshot.RestartAvailable = Value(match, "canRestart").Equals("True", StringComparison.OrdinalIgnoreCase);
            bool loaded = Value(status, "mapLoaded").Equals("True", StringComparison.OrdinalIgnoreCase);
            if (pendingBots > 0 && loaded)
            {
                int count = pendingBots - snapshot.Bots.Count;
                if (count > 0) CommandSdk("!bots add " + count);
                pendingBots = 0;
            }
        }
        catch (Exception error)
        {
            sdkReady = false;
            if (snapshot.Error == null && DateTime.UtcNow - starting > TimeSpan.FromSeconds(8)) snapshot.Error = error.Message;
        }
        // A failed pipe read is not an empty roster. Only a successful reply can remove bots.
        if (!snapshot.Sdk && botPipe != null) snapshot.Bots.AddRange(lastBots);
        MergeRoster(snapshot);
        RefreshQueue(snapshot, deaths);
        foreach (var item in bannedPlayers) snapshot.Bans[item.Key] = item.Value;
        foreach (var item in playerPings) snapshot.Pings[item.Key] = item.Value;
        foreach (var item in teamKills) snapshot.TeamKills[item.Key] = item.Value;
        return snapshot;
    }

    void ReadRconBatch(string[] messages, StatusSnapshot snapshot, ISet<string> deaths)
    {
        // A PONG alone only proves the connection is alive. SERVERAB follows the player request.
        bool observed = messages.Any(message => message.StartsWith("SERVERAB:", StringComparison.OrdinalIgnoreCase));
        if (observed) rosterPoll++;
        foreach (string message in messages) ReadRconLine(message, snapshot, deaths);
        // Player-list replies arrive as separate packets, with no end marker.
        if (!observed) return;
        foreach (string key in rosterSeen.Where(item => rosterPoll - item.Value >= 2).Select(item => item.Key).ToArray())
            ForgetPlayer(key);
    }

    void ReadRconLine(string message, StatusSnapshot snapshot, ISet<string> deaths)
    {
        string[] fields = BotRcon.PlayerFields(message);
        if (fields != null)
        {
            fields[0] = AccountId(fields[0]);
            fields[1] = fields[1].Trim();
            fields[3] = fields[3].Trim();
            if (fields[3].Length != 0)
            {
                string key = Key(fields);
                rconPlayers[key] = fields;
                rosterSeen[key] = rosterPoll;
            }
            return;
        }
        int colon = message.IndexOf(':');
        if (colon < 0)
        {
            if (message != "PONG") Record(message);
            return;
        }
        string text = message.Substring(colon + 1).Trim();
        string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        switch (message.Substring(0, colon).ToUpperInvariant())
        {
            case "SERVERAB":
                snapshot.Balance = text;
                break;
            case "CHANGE LEVEL":
                nativeMap = snapshot.Map = text;
                teamKills.Clear();
                Record(message);
                break;
            case "PLAYERPING":
                if (parts.Length > 1) playerPings[RconPlayerKey(parts[0])] = parts[1];
                break;
            case "KILL":
                if (parts.Length > 2)
                {
                    string killerKey = RconPlayerKey(parts[0]), victimKey = RconPlayerKey(parts[2]);
                    if (victimKey != "0") deaths.Add(victimKey);
                    string[] killer, victim;
                    if (killerKey != victimKey && knownPlayers.TryGetValue(killerKey, out killer) &&
                        knownPlayers.TryGetValue(victimKey, out victim) && killer[1] == victim[1])
                    {
                        int count;
                        teamKills.TryGetValue(killerKey, out count);
                        teamKills[killerKey] = count + 1;
                    }
                }
                Record(message);
                break;
            case "LOGOUT":
                if (!ForgetPlayer(RconPlayerKey(text)) && parts.Length > 0) ForgetPlayer(RconPlayerKey(parts[0]));
                Record(message);
                break;
            case "TEAM CHANGE":
                string[] member;
                if (parts.Length > 1 && rconPlayers.TryGetValue(RconPlayerKey(parts[0]), out member)) member[1] = parts[1];
                break;
            case "BAN ITEM":
            case "BAN ADDED":
                int id = Array.FindLastIndex(parts, part => { ulong number; return ulong.TryParse(part, out number) && number != 0; });
                if (id >= 0) bannedPlayers[parts[id]] = id == 0 ? parts[0] : string.Join(" ", parts.Take(id)) + " · " + parts[id];
                if (message.StartsWith("BAN ADDED:", StringComparison.OrdinalIgnoreCase)) Record(message);
                break;
            case "BAN REMOVE":
                if (parts.Length > 0) bannedPlayers.Remove(parts[0]);
                Record(message);
                break;
            default:
                Record(message);
                break;
        }
    }

    static string RconPlayerKey(string value)
    {
        string id = AccountId(value);
        return id.Length == 0 ? value : id;
    }

    bool ForgetPlayer(string key)
    {
        rosterSeen.Remove(key);
        playerPings.Remove(key);
        teamKills.Remove(key);
        queuedPlayers.Remove(key);
        return rconPlayers.Remove(key);
    }

    void MergeRoster(StatusSnapshot snapshot)
    {
        var botIds = snapshot.Bots.ToDictionary(bot => Value(bot, "name").Trim(), bot => Value(bot, "playerId"),
            StringComparer.OrdinalIgnoreCase);
        var accountNames = new HashSet<string>(rconPlayers.Values.Where(HasAccount).Select(person => person[3]),
            StringComparer.OrdinalIgnoreCase);
        foreach (var person in rconPlayers)
        {
            string name = person.Value[3];
            string botId;
            if (botIds.TryGetValue(name, out botId) && (!HasAccount(person.Value) || person.Value[0] == botId)) continue;
            if (!HasAccount(person.Value) && accountNames.Contains(name)) continue;
            snapshot.Players[person.Key] = (string[])person.Value.Clone();
        }
        foreach (var bot in snapshot.Bots)
        {
            string name = Value(bot, "name").Trim();
            if (name.Length != 0 && !snapshot.Players.ContainsKey(name))
                snapshot.Players[name] = new[] { "", Value(bot, "team"), "", name, "—", "—" };
        }
    }

    void RefreshQueue(StatusSnapshot snapshot, ISet<string> deaths)
    {
        if (snapshot.Sdk)
        {
            var activeBots = new HashSet<string>(snapshot.Bots.Select(bot => Value(bot, "name")), StringComparer.OrdinalIgnoreCase);
            foreach (string name in botPawns.Keys.Where(name => !activeBots.Contains(name)).ToArray())
                botPawns.Remove(name);
        }
        foreach (var bot in snapshot.Bots)
        {
            string name = Value(bot, "name"), currentPawn = Value(bot, "pawn"), previousPawn;
            string[] record;
            string team = Value(bot, "team");
            if (team.Length != 0 && snapshot.Players.TryGetValue(name, out record) && !HasAccount(record))
                record[1] = team;
            if (botPawns.TryGetValue(name, out previousPawn) && previousPawn != "" && previousPawn != currentPawn)
                deaths.Add(name);
            botPawns[name] = currentPawn;
        }
        knownPlayers.Clear();
        foreach (var person in snapshot.Players) knownPlayers[person.Key] = person.Value;
        queuedPlayers.RemoveWhere(key => !knownPlayers.ContainsKey(key));
        try
        {
            foreach (string key in deaths) CompleteSwitch(key);
            if (activeBalanceEnabled && snapshot.Rcon) QueueBalance();
        }
        catch (Exception error) { snapshot.Error = error.Message; }
        snapshot.Queued = queuedPlayers.Count;
    }

    static string[] PlayerRow(string[] fields, StatusSnapshot snapshot)
    {
        string key = Key(fields), ping;
        int teamKillCount;
        snapshot.Pings.TryGetValue(key, out ping);
        snapshot.TeamKills.TryGetValue(key, out teamKillCount);
        return new[]
        {
            fields[3], Team(fields[1]), fields[2], ping ?? "—",
            fields.Length > 4 ? fields[4] : "—",
            fields.Length > 5 ? fields[5] : "—", teamKillCount.ToString()
        };
    }

    bool DetectLocalServer()
    {
        string executable = Path.Combine(root, "Binaries", "HFDedicated.exe");
        bool active = false;
        foreach (var process in Process.GetProcessesByName("HFDedicated"))
        {
            using (process)
            {
                try { active |= executable.Equals(process.MainModule.FileName, StringComparison.OrdinalIgnoreCase); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return active;
    }

    Dictionary<string, object> RequestBots(object packet)
    {
        if (botPipe == null) throw new IOException("Модуль болванчиков недоступен.");
        return EngineBotModule.Request(botPipe, packet);
    }

    object Bridge(string name, string line = null)
    {
        object packet = line == null ? (object)new { id = 1, cmd = name } : new { id = 1, cmd = name, line = line };
        var reply = RequestBots(packet);
        object status, result;
        if (reply == null || !reply.TryGetValue("ok", out status) || !Equals(status, true) ||
            !reply.TryGetValue("result", out result))
            throw new IOException(string.IsNullOrEmpty(Value(reply, "error")) ? "Серверный модуль отклонил запрос." : Value(reply, "error"));
        return result;
    }

    static IEnumerable List(object value) { return value as IEnumerable ?? new object[0]; }

    static string Value(Dictionary<string, object> values, string key)
    {
        object value;
        return values != null && values.TryGetValue(key, out value) ? Convert.ToString(value) ?? "" : "";
    }

    static bool IsSpectator(string value) { return value == "2" || value == "3" || value == "255"; }

    static string Team(string value)
    {
        return value == "0" ? T("Корея") : value == "1" ? T("США") :
            IsSpectator(value) ? T("Наблюдатель") : value;
    }

    void Save(Action action, string message)
    {
        try { action(); SetNotice(message); }
        catch (Exception error) { Error(error); }
    }

    void Copy(Func<string> read)
    {
        try
        {
            string value = read();
            if (string.IsNullOrEmpty(value)) { SetNotice("Пароль игры не задан."); return; }
            Clipboard.SetText(value);
            SetNotice("Скопировано в буфер обмена.");
        }
        catch (Exception error) { Error(error); }
    }

    string ServerAddress()
    {
        IPAddress bind;
        if (IPAddress.TryParse(profile.Read("IPAddress"), out bind) &&
            !bind.Equals(IPAddress.Any))
            return bind + ":" + QueryPort;
        var ip = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up && item.Name.Equals("Radmin VPN", StringComparison.OrdinalIgnoreCase))
            .SelectMany(item => item.GetIPProperties().UnicastAddresses)
            .Select(entry => entry.Address).FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork);
        return (ip == null ? "127.0.0.1" : ip.ToString()) + ":" + QueryPort;
    }

    IPAddress LocalAddress()
    {
        IPAddress bind;
        return IPAddress.TryParse(profile.Read("IPAddress"), out bind) &&
            bind.AddressFamily == AddressFamily.InterNetwork && !bind.Equals(IPAddress.Any) ? bind : IPAddress.Loopback;
    }

    void DisposeRcon() { if (rcon != null) { rcon.Dispose(); rcon = null; } rconReady = false; }

    void ResetConnection()
    {
        DisposeRcon();
        sdkReady = false;
        restartAvailable = false;
        nativeMap = null;
        rconBacklog.Clear();
        knownPlayers.Clear();
        rconPlayers.Clear();
        rosterSeen.Clear();
        rosterPoll = 0;
        bannedPlayers.Clear();
        playerPings.Clear();
        teamKills.Clear();
        queuedPlayers.Clear();
        botPawns.Clear();
        lastBots.Clear();
    }

    void Record(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.IndexOf("PASS:", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0) return;
        journal.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
        if (journal.Count > 240) journal.RemoveAt(0);
    }

    void SetNotice(string message)
    {
        noticeSource = message;
        notice.Text = LauncherText.Message(message);
    }

    void Error(Exception error) { SetNotice(error.Message); Record(error.Message); }

    // Selection changes can fire during a background poll. Use only the displayed snapshot.
    void UpdateSelection()
    {
        string[] person = SelectedPlayer();
        int botNumber;
        bool selected = !pendingAction && person != null;
        bool rconAction = selected && lastSnapshot.Rcon;
        bool botAction = selected && lastSnapshot.Sdk && BotNumber(person, out botNumber) &&
            lastSnapshot.Bots.Any(bot => Value(bot, "name").Equals(person[3], StringComparison.OrdinalIgnoreCase));
        bool observing = person != null && IsSpectator(person[1]);
        kick.Enabled = ban.Enabled = rconAction && HasAccount(person);
        spectate.Enabled = kick.Enabled && !observing;
        mute.Enabled = unmute.Enabled = rconAction;
        kill.Enabled = forceSwap.Enabled = !observing && (botAction || kick.Enabled);
        swap.Enabled = forceSwap.Enabled && (person[1] == "0" || person[1] == "1");
        unban.Enabled = !pendingAction && lastSnapshot.Rcon && banned.SelectedItems.Count != 0;
        removeBot.Enabled = !pendingAction && lastSnapshot.Sdk && SelectedBotNumber().HasValue;
    }

    void UpdateButtons()
    {
        UpdateSelection();
        start.Enabled = !busy && !detected && remote == null;
        folder.Enabled = start.Enabled;
        stop.Enabled = !busy && ownedServer != null;
        refresh.Enabled = !busy;
        restart.Enabled = restartOnMaps.Enabled = !busy && (botPipe != null && remote == null ? restartAvailable : rconReady);
        serverBalance.Enabled = activeBalance.Enabled = balanceNow.Enabled = !busy && rconReady;
        forceBalance.Enabled = balanceNow.Enabled && queuedPlayers.Count > 0;
        nextMap.Enabled = !busy && rconReady && (!sdkReady || roundAvailable);
        send.Enabled = !busy && rconReady;
        connectRcon.Enabled = rconAddress.Enabled = rconPort.Enabled = rconPassword.Enabled = !busy && !detected && remote == null;
        disconnectRcon.Enabled = !busy && remote != null;
        addBots.Enabled = addKorea.Enabled = addUsa.Enabled = removeBots.Enabled = !busy && sdkReady;
        restartServer.Enabled = !busy && ownedServer != null && remote == null && rconReady;
        finishByScore.Enabled = koreaWin.Enabled = usaWin.Enabled = draw.Enabled = !busy && roundAvailable;
        saveSettings.Enabled = saveRotation.Enabled = createProfile.Enabled = loadProfile.Enabled = profiles.Enabled = !busy && !detected;
        deleteProfile.Enabled = createProfile.Enabled && profile.CanArchive;
    }

    static void SetRows(ListView view, IEnumerable<string[]> rows, IEnumerable<object> tags = null)
    {
        object[] rowTags = tags == null ? new object[0] : tags.ToArray();
        var existing = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<ListViewItem>();
        foreach (ListViewItem item in view.Items)
        {
            string key = RowKey(item.Text, item.Tag);
            ListViewItem previous;
            if (existing.TryGetValue(key, out previous))
            {
                duplicates.Add(item.Selected ? previous : item);
                if (item.Selected) existing[key] = item;
            }
            else existing.Add(key, item);
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool updating = false;
        try
        {
            int index = 0;
            foreach (string[] row in rows)
            {
                object tag = index < rowTags.Length ? rowTags[index] : null;
                string key = RowKey(row[0], tag);
                index++;
                if (!used.Add(key)) continue;
                ListViewItem item;
                if (!existing.TryGetValue(key, out item))
                {
                    if (!updating) { view.BeginUpdate(); updating = true; }
                    item = view.Items.Add(new ListViewItem(row));
                }
                else for (int i = 0; i < row.Length; ++i)
                {
                    if (item.SubItems[i].Text == row[i]) continue;
                    if (!updating) { view.BeginUpdate(); updating = true; }
                    item.SubItems[i].Text = row[i];
                }
                item.Tag = tag;
            }
            foreach (var item in duplicates.Concat(existing.Where(pair => !used.Contains(pair.Key)).Select(pair => pair.Value)))
            {
                if (!updating) { view.BeginUpdate(); updating = true; }
                item.Remove();
            }
        }
        finally { if (updating) view.EndUpdate(); }
        if (updating) LauncherTheme.FitColumns(view);
    }

    static string RowKey(string name, object tag)
    {
        var player = tag as string[];
        return player != null ? Key(player) : tag as string ?? name;
    }

    static TabPage Page(string title, Control content, params Control[] tools)
    {
        var page = new TabPage(title);
        var layout = PageLayout();
        var toolBar = Bar();
        toolBar.Controls.AddRange(tools);
        layout.Controls.Add(toolBar, 0, 0);
        layout.Controls.Add(content, 0, 1);
        page.Controls.Add(layout);
        return page;
    }

    static TableLayoutPanel PageLayout()
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return layout;
    }

    static FlowLayoutPanel Bar() { return new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty }; }

    static Label InlineLabel(string title)
    {
        return new Label { Text = title, AutoSize = true, Margin = new Padding(4, 8, 7, 0), ForeColor = Muted };
    }

    static Button NewButton(string text) { var button = new LauncherButton(); Configure(button, text); return button; }

    static void Configure(Button button, string text, bool primary = false)
    {
        button.Text = text;
        button.AutoSize = true;
        button.Height = 34;
        button.Padding = new Padding(7, 2, 7, 2);
        LauncherTheme.StyleButton(button, primary);
    }

    sealed class BufferedListView : ListView
    {
        internal BufferedListView() { DoubleBuffered = true; }
    }

    static ListView Grid(params string[] columns)
    {
        var view = new BufferedListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill };
        foreach (string column in columns) view.Columns.Add(column, column == columns[0] ? 235 : 155);
        return view;
    }

    static RichTextBox LogBox()
    {
        return new RichTextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false,
            Font = new Font("Consolas", 10), DetectUrls = false
        };
    }

    sealed class StatusSnapshot
    {
        public readonly Dictionary<string, string[]> Players = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        public readonly List<Dictionary<string, object>> Bots = new List<Dictionary<string, object>>();
        public readonly Dictionary<string, string> Bans = new Dictionary<string, string>();
        public readonly Dictionary<string, string> Pings = new Dictionary<string, string>();
        public readonly Dictionary<string, int> TeamKills = new Dictionary<string, int>();
        public bool Active, Rcon, Sdk;
        public bool? Vac;
        public bool Round, RestartAvailable;
        public int Queued;
        public string Map, Balance, Error;
    }
}
