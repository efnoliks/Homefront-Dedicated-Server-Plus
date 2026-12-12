using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

static class PortableLauncher
{
    const string InstallationPreference = "HFDSP-Launcher.path";

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        LauncherText.Load(directory);
        using (var mutex = new Mutex(false, "HomefrontDedicatedServerPlus"))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                MessageBox.Show(LauncherText.T("HFDSP уже открыт."), "Homefront Dedicated Server Plus");
                return;
            }
            try
            {
                string selected = args.Length == 1 ? args[0] : SavedInstallation(directory);
                var server = ServerInstallation.Discover(directory, selected, ServerInstallation.SteamRoots()).FirstOrDefault();
                if (server == null)
                {
                    using (var picker = new InstallationPicker(directory, selected))
                    {
                        if (picker.ShowDialog() != DialogResult.OK) return;
                        server = picker.Selection;
                    }
                }
                if (ConfirmDefaultProfile(server))
                    Application.Run(new BotAdminWindow(server, directory));
            }
            catch (Exception error) { MessageBox.Show(LauncherText.Message(error.Message), "Homefront Dedicated Server Plus",
                MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    internal static string SavedInstallation(string launcher)
    {
        string data = LocalServer.DataDirectory(launcher);
        string selected = ServerInstallation.ReadOptional(Path.Combine(data, InstallationPreference)).Trim();
        return selected.Length != 0 ? selected :
            ServerInstallation.ReadOptional(Path.Combine(launcher, InstallationPreference)).Trim();
    }

    internal static void RememberInstallation(string launcher, string server)
    {
        string data = LocalServer.DataDirectory(launcher);
        string path = Path.Combine(data, InstallationPreference);
        try
        {
            Directory.CreateDirectory(data);
            if (ServerInstallation.ReadOptional(path).Trim() != server)
                File.WriteAllText(path, server + Environment.NewLine);
            File.Delete(Path.Combine(launcher, InstallationPreference));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static bool ConfirmDefaultProfile(ServerInstallation server, IWin32Window owner = null)
    {
        return BotAdminProfile.Names(server.Root).Length != 0 ||
            LauncherTheme.Confirm(owner, "Homefront Dedicated Server Plus",
                LauncherText.T("Профилей сервера пока нет. Создать профиль HFDSP с настройками по умолчанию?"),
                "Создать");
    }
}

sealed class InstallationPicker : Form
{
    readonly string baseDirectory;
    readonly ComboBox folder = new LauncherComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
    readonly Label state = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button browse = new LauncherButton { Text = "Обзор…", Dock = DockStyle.Fill };
    readonly Button discover = new LauncherButton { Text = "Найти автоматически", AutoSize = true };
    readonly Button install = new LauncherButton { Text = "Установить через Steam", AutoSize = true };
    readonly Button select = new LauncherButton { Text = "Выбрать папку", AutoSize = true };
    readonly Button cancel = new LauncherButton { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
    readonly System.Windows.Forms.Timer scan = new System.Windows.Forms.Timer { Interval = 240 };
    internal ServerInstallation Selection { get; private set; }

    internal InstallationPicker(string baseDirectory, string initialFolder, bool showLanguage = true)
    {
        this.baseDirectory = baseDirectory;
        Text = "Папка Homefront Dedicated Server";
        Font = LauncherTheme.BodyFont;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(680, 303);
        MinimumSize = new Size(590, 342);
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        AcceptButton = select;
        CancelButton = cancel;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12),
            ColumnCount = 1, RowCount = 6 };
        foreach (int height in new[] { 98, 26, 34, 41, 40 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);

        layout.Controls.Add(LauncherTheme.Artwork(showLanguage ? LauncherTheme.LanguageSwitch(ChangeLanguage) : null), 0, 0);
        layout.Controls.Add(new Label { Text = "Папка сервера", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        var path = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        path.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        path.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        path.Controls.Add(folder, 0, 0);
        path.Controls.Add(browse, 1, 0);
        folder.AccessibleName = "Папка Homefront Dedicated Server";
        layout.Controls.Add(path, 0, 2);
        layout.Controls.Add(state, 0, 3);

        var search = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        LauncherTheme.StyleButton(select, true);
        foreach (var button in new[] { select, cancel, discover, install })
            button.Height = 34;
        search.Controls.AddRange(new Control[] { discover, install });
        actions.Controls.AddRange(new Control[] { select, cancel });
        layout.Controls.Add(search, 0, 4);
        layout.Controls.Add(actions, 0, 5);

        scan.Tick += (sender, e) => ValidateFolder();
        folder.TextChanged += (sender, e) => SelectPending();
        folder.SelectedIndexChanged += (sender, e) => ValidateFolder();
        browse.Click += (sender, e) => ChooseFolder();
        discover.Click += (sender, e) => FindFolders(folder.Text);
        install.Click += (sender, e) =>
        {
            try { Process.Start(new ProcessStartInfo(ServerInstallation.InstallUri) { UseShellExecute = true }); }
            catch (Exception) { state.Text = LauncherText.T("Откройте Steam и установите Homefront Dedicated Server в разделе «Инструменты»."); }
        };
        select.Click += (sender, e) =>
        {
            ValidateFolder();
            if (Selection != null) DialogResult = DialogResult.OK;
        };
        LauncherTheme.Apply(this);
        LauncherText.Apply(this);
        FindFolders(initialFolder);
    }

    void ChangeLanguage()
    {
        LauncherText.Apply(this);
        ValidateFolder();
    }

    void SelectPending()
    {
        Selection = null;
        select.Enabled = false;
        scan.Stop();
        scan.Start();
    }

    void FindFolders(string preferred)
    {
        var installations = ServerInstallation.Discover(baseDirectory, preferred, ServerInstallation.SteamRoots());
        folder.Items.Clear();
        foreach (var server in installations) folder.Items.Add(server.Root);
        if (installations.Length != 0) folder.SelectedIndex = 0;
        else folder.Text = preferred;
        ValidateFolder();
        if (installations.Length == 0 && string.IsNullOrWhiteSpace(folder.Text))
            state.Text = LauncherText.T("Укажите установленную копию сервера или откройте установку через Steam.");
    }

    void ChooseFolder()
    {
        using (var dialog = new FolderBrowserDialog
        {
            Description = LauncherText.T("Выберите папку Homefront Dedicated Server"),
            ShowNewFolderButton = false,
            SelectedPath = Directory.Exists(folder.Text.Trim()) ? folder.Text.Trim() : baseDirectory
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            folder.Text = dialog.SelectedPath;
            ValidateFolder();
        }
    }

    void ValidateFolder()
    {
        scan.Stop();
        try
        {
            Selection = ServerInstallation.Open(folder.Text);
            state.ForeColor = LauncherTheme.Online;
            state.Text = LauncherText.T("Найден Homefront Dedicated Server.");
        }
        catch (Exception error)
        {
            Selection = null;
            state.ForeColor = LauncherTheme.Muted;
            state.Text = LauncherText.Message(error.Message);
        }
        select.Enabled = Selection != null;
        install.Visible = Selection == null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) scan.Dispose();
        base.Dispose(disposing);
    }
}
