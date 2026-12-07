using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class Program {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string windowClass, string title);

    static int Print(IEnumerable<string> lines) {
        var text = Encoding.UTF8.GetBytes(String.Join("\n", lines));
        using (var output = Console.OpenStandardOutput()) output.Write(text, 0, text.Length);
        return 0;
    }

    static void ShowRunningWindow() {
        var window = FindWindow(null, MainForm.Title);
        if (window == IntPtr.Zero) return;
        ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    [STAThread]
    static int Main(string[] args) {
        string configFile = null;
        if (args.Length >= 2 && args[0] == "--config") {
            configFile = args[1];
            args = args.Skip(2).ToArray();
        }
        if (args.Length == 2 && args[0] == "--describe") return Print(MainForm.Describe(Account.Parse(File.ReadAllText(args[1]))));
        if (args.Length == 2 && args[0] == "--move-plan") {
            var listed = Account.Parse(File.ReadAllText(args[1])) ?? new List<Account>();
            var destination = MovePlan.DefaultDestination(listed);
            var sources = MovePlan.DefaultSources(listed, destination);
            var shown = new List<string> { "to: " + (destination >= 0 ? listed[destination].Label : "none") };
            shown.AddRange(sources.Select(index => "from: " + listed[index].Label));
            shown.Add(MovePlan.Summary(listed, destination, sources));
            shown.Add("button: " + MovePlan.ButtonText(listed, destination, sources));
            return Print(shown);
        }
        if (args.Length == 2 && args[0] == "--progress") {
            var state = new ProgressState(0);
            var shown = new List<string>();
            foreach (var line in File.ReadAllLines(args[1])) {
                var row = Json.Parse(line) as IDictionary<string, object>;
                if (row == null) continue;
                if (Json.Flag(row, "done")) state.Finish(ProgressState.Succeeded(row), ProgressState.Summary(row, null));
                else if (Json.Text(row, "error") != null || Json.Text(row, "reason") != null) state.Finish(false, Json.Text(row, "error") ?? Json.Text(row, "reason"));
                else state.Apply(row, 0);
                shown.Add(state.Percent + " | " + state.Detail + " | " + state.Step);
            }
            return Print(shown);
        }
        if (args.Length == 5 && args[0] == "--sessions-view") {
            var now = double.Parse(args[2], CultureInfo.InvariantCulture);
            var account = SessionAccount.Parse(File.ReadAllText(args[1]))[int.Parse(args[3], CultureInfo.InvariantCulture)];
            return Print(Session.Matching(account.Sessions, args[4]).Select(session => String.Join(" | ", session.Key, session.DisplayTitle, session.Folder, Words.Ago(session.ActiveAt, now), session.State)));
        }
        if (args.Length == 3 && args[0] == "--history-view") {
            var now = double.Parse(args[2], CultureInfo.InvariantCulture);
            return Print(PastMove.Parse(File.ReadAllText(args[1])).Select(move => String.Join(" | ", Words.Ago(move.StartedAt, now), move.From, move.To, Words.Sessions(move.Moved), move.Status)));
        }
        if (args.Length == 2 && args[0] == "--move-args") {
            var request = Json.Parse(File.ReadAllText(args[1])) as IDictionary<string, object>;
            return Print(MoveRequest.Arguments(Json.Text(request, "from"), Json.Text(request, "to"), Json.List(request, "sessions").OfType<string>().ToList(), Json.Number(request, "total") ?? 0));
        }
        bool created;
        using (var single = new Mutex(true, "ClaudeTransplantApp", out created)) {
            if (!created) { ShowRunningWindow(); return 0; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(Config.Load(configFile)));
        }
        return 0;
    }
}

static class Json {
    static readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    public static object Parse(string text) {
        try { return serializer.DeserializeObject(text); } catch { return null; }
    }
    public static string Text(IDictionary<string, object> row, string key) {
        object value;
        return row != null && row.TryGetValue(key, out value) && value is string ? (string)value : null;
    }
    public static bool Flag(IDictionary<string, object> row, string key) {
        object value;
        return row != null && row.TryGetValue(key, out value) && value is bool && (bool)value;
    }
    public static int? Number(IDictionary<string, object> row, string key) {
        object value;
        if (row == null || !row.TryGetValue(key, out value) || value == null) return null;
        if (value is int) return (int)value;
        if (value is decimal) return (int)(decimal)value;
        if (value is double) return (int)(double)value;
        return null;
    }
    public static double? Real(IDictionary<string, object> row, string key) {
        object value;
        if (row == null || !row.TryGetValue(key, out value) || value == null) return null;
        if (value is int) return (int)value;
        if (value is long) return (long)value;
        if (value is decimal) return (double)(decimal)value;
        if (value is double) return (double)value;
        return null;
    }
    public static IDictionary<string, object> Row(IDictionary<string, object> row, string key) {
        object value;
        return row != null && row.TryGetValue(key, out value) ? value as IDictionary<string, object> : null;
    }
    public static IEnumerable<object> List(IDictionary<string, object> row, string key) {
        object value;
        return row != null && row.TryGetValue(key, out value) && value is object[] ? (object[])value : new object[0];
    }
}

class Config {
    public string Node;
    public string Script;
    public string[] NodeArgs;
    public static Config Load(string file) {
        var row = Json.Parse(File.ReadAllText(file ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.json"))) as IDictionary<string, object>;
        return new Config {
            Node = Json.Text(row, "node"),
            Script = Json.Text(row, "script"),
            NodeArgs = Json.List(row, "nodeArgs").OfType<string>().ToArray()
        };
    }
}

class Account {
    public string Selector;
    public string Label;
    public int? Sessions;
    public bool Active;
    public bool SignedIn;
    public double? ActiveAt;
    public string Pending;
    public string PendingAction;
    public static List<Account> Parse(string text) {
        var rows = Json.Parse(text) as object[];
        if (rows == null) return null;
        return rows.OfType<IDictionary<string, object>>().Select(row => new Account {
            Selector = Json.Text(row, "account") + " " + Json.Text(row, "org"),
            Label = Json.Text(row, "label") ?? Json.Text(row, "email") ?? Json.Text(row, "account"),
            Sessions = Json.Number(row, "sessions"),
            Active = Json.Flag(row, "active"),
            SignedIn = Json.Flag(row, "signedIn"),
            ActiveAt = Json.Real(row, "activeAt"),
            Pending = Json.Text(row, "pending"),
            PendingAction = Json.Text(row, "pendingAction")
        }).ToList();
    }
    public string Summary {
        get {
            var parts = new List<string> { Label };
            if (Sessions.HasValue) parts.Add(Sessions.Value + (Sessions.Value == 1 ? " session" : " sessions"));
            if (Active) parts.Add("signed in");
            return String.Join(" · ", parts);
        }
    }
    public string PendingSummary {
        get {
            if (Pending == null) return null;
            var work = Pending == "undo" ? "Undo waiting" : Pending == "cloud" ? "cloud cleanup waiting" : "move waiting";
            var action = PendingAction == "finish" ? "press Finish" : PendingAction == "restart" ? "Finish restarts Claude" : PendingAction == "sign-in" ? "sign Claude into this account" : PendingAction == "blocked" ? "needs attention" : "retrying automatically";
            return work + ", " + action;
        }
    }
}

static class Words {
    public static string Sessions(int count) { return count + (count == 1 ? " session" : " sessions"); }

    public static string Ago(double at, double now) {
        if (at <= 0) return "-";
        var seconds = Math.Max(0, (now - at) / 1000);
        if (seconds < 60) return "just now";
        if (seconds < 3600) return (int)(seconds / 60) + "m ago";
        if (seconds < 172800) return (int)(seconds / 3600) + "h ago";
        return (int)(seconds / 86400) + "d ago";
    }

    public static double Now() { return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
}

class Session {
    public string Id;
    public string SessionId;
    public string Title;
    public string Cwd;
    public bool Archived;
    public bool Open;
    public double ActiveAt;

    public string Key { get { return Id ?? SessionId; } }
    public string DisplayTitle { get { return String.IsNullOrWhiteSpace(Title) ? "Untitled" : Title; } }
    public string State { get { return Open ? (Archived ? "Open now, archived" : "Open now") : Archived ? "Archived" : ""; } }

    public string Folder {
        get {
            var trimmed = (Cwd ?? "").TrimEnd('/', '\\');
            var cut = trimmed.LastIndexOfAny(new[] { '/', '\\' });
            return cut < 0 ? trimmed : trimmed.Substring(cut + 1);
        }
    }

    public static IEnumerable<Session> Matching(IEnumerable<Session> sessions, string query) {
        var wanted = (query ?? "").Trim();
        if (wanted.Length == 0) return sessions;
        return sessions.Where(session => (session.Title ?? "").IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0 || (session.Cwd ?? "").IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}

class SessionAccount {
    public string Selector;
    public List<Session> Sessions;

    public static List<SessionAccount> Parse(string text) {
        var rows = Json.Parse(text) as object[];
        if (rows == null) return new List<SessionAccount>();
        return rows.OfType<IDictionary<string, object>>().Select(row => new SessionAccount {
            Selector = Json.Text(row, "account") + " " + Json.Text(row, "org"),
            Sessions = Json.List(row, "sessions").OfType<IDictionary<string, object>>().Select(session => new Session {
                Id = Json.Text(session, "id"),
                SessionId = Json.Text(session, "sessionId"),
                Title = Json.Text(session, "title"),
                Cwd = Json.Text(session, "cwd"),
                Archived = Json.Flag(session, "archived"),
                Open = Json.Flag(session, "open"),
                ActiveAt = Json.Real(session, "activeAt") ?? 0
            }).Where(session => session.Key != null).ToList()
        }).ToList();
    }
}

class PastMove {
    public double StartedAt;
    public string From;
    public string To;
    public int Moved;
    public int Held;
    public int PendingCloud;
    public bool Open;
    public bool Latest;

    public string Status {
        get {
            if (!Open) return "Done";
            return "Unfinished" + (Held > 0 ? ", " + Held + " waiting" : PendingCloud > 0 ? ", cloud cleanup waiting" : "");
        }
    }

    public static List<PastMove> Parse(string text) {
        var rows = Json.Parse(text) as object[];
        if (rows == null) return new List<PastMove>();
        return rows.OfType<IDictionary<string, object>>().Select(row => {
            DateTimeOffset started;
            var known = DateTimeOffset.TryParse(Json.Text(row, "startedAt") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out started);
            return new PastMove {
                StartedAt = known ? started.ToUnixTimeMilliseconds() : 0,
                From = String.Join(", ", Json.List(row, "from").OfType<string>()),
                To = Json.Text(row, "to") ?? "",
                Moved = Json.Number(row, "moved") ?? 0,
                Held = Json.Number(row, "held") ?? 0,
                PendingCloud = Json.Number(row, "pendingCloud") ?? 0,
                Open = Json.Flag(row, "open"),
                Latest = Json.Flag(row, "latest")
            };
        }).ToList();
    }
}

static class MoveRequest {
    public static List<string> Arguments(string from, string to, List<string> sessions, int total) {
        var args = new List<string> { "--from", from, "--to", to };
        if (sessions.Count < total) foreach (var session in sessions) { args.Add("--session"); args.Add(session); }
        args.Add("--cloud");
        args.Add("--json");
        return args;
    }
}

class MainForm : Form {
    public const string Title = "Claude Transplant";
    readonly Config config;
    readonly ListBox accountList = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 46, IntegralHeight = false };
    readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
    readonly TextBox search = new TextBox { Dock = DockStyle.Fill };
    readonly Button selectAll = new Button { Text = "Select all", AutoSize = true };
    readonly ListView sessionList = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };
    readonly ComboBox destination = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290 };
    readonly Label summary = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button move = new Button { Text = "Move", AutoSize = true, Enabled = false, Anchor = AnchorStyles.Right };
    readonly ListView historyList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
    readonly Button undo = new Button { Text = "Undo last move", AutoSize = true, Enabled = false };
    readonly Button finish = new Button { Text = "Finish", AutoSize = true, Enabled = false };
    readonly Button keepLocal = new Button { Text = "Keep local", AutoSize = true, Enabled = false };
    readonly Button refresh = new Button { Text = "Refresh", AutoSize = true };
    readonly TableLayoutPanel progressPanel = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Padding = new Padding(12, 8, 12, 10), Visible = false };
    readonly Label progressHeading = new Label { AutoSize = true };
    readonly ProgressBar bar = new ProgressBar { Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Continuous, Dock = DockStyle.Fill, Height = 16 };
    readonly Label progressDetail = new Label { AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
    readonly Label progressStep = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
    readonly Label status = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(2, 6, 0, 0) };
    readonly HashSet<string> ticked = new HashSet<string>();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer ticker = new System.Windows.Forms.Timer { Interval = 250 };
    List<Account> accounts = new List<Account>();
    List<SessionAccount> sessionAccounts = new List<SessionAccount>();
    List<PastMove> history = new List<PastMove>();
    List<Account> destinations = new List<Account>();
    bool filling;
    bool running;
    bool approvalAttempted;
    string[] operationArgs;
    string progressTitle;
    ProgressState progress;
    IDictionary<string, object> plan;
    IDictionary<string, object> done;
    IDictionary<string, object> failure;

    public MainForm(Config config) {
        this.config = config;
        Text = Title;
        Icon = Glyph();
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(980, 620);
        MinimumSize = new Size(780, 480);
        progressHeading.Font = new Font(Font, FontStyle.Bold);

        var accountsHeading = new Label { Text = "Accounts", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(2, 4, 0, 6) };
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 8, 4, 8) };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.Controls.Add(accountsHeading);
        left.Controls.Add(accountList);
        left.Controls.Add(status);

        var filter = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1 };
        filter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filter.Controls.Add(new Label { Text = "Search", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 0, 6, 0) });
        filter.Controls.Add(search);
        filter.Controls.Add(selectAll);

        sessionList.Columns.Add("Session", 360);
        sessionList.Columns.Add("Folder", 150);
        sessionList.Columns.Add("Last active", 90);
        sessionList.Columns.Add("State", 140);

        var target = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1, Padding = new Padding(0, 2, 0, 0) };
        target.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        target.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        target.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        target.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        target.Controls.Add(new Label { Text = "Move to", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 0, 6, 0) });
        target.Controls.Add(destination);
        target.Controls.Add(new Label { AutoSize = true });
        target.Controls.Add(move);

        var sessionsLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(8) };
        sessionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sessionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sessionsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        sessionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionsLayout.Controls.Add(filter);
        sessionsLayout.Controls.Add(sessionList);
        sessionsLayout.Controls.Add(summary);
        sessionsLayout.Controls.Add(target);
        var sessionsPage = new TabPage("Sessions");
        sessionsPage.Controls.Add(sessionsLayout);

        historyList.Columns.Add("When", 80);
        historyList.Columns.Add("From", 250);
        historyList.Columns.Add("To", 190);
        historyList.Columns.Add("Moved", 90);
        historyList.Columns.Add("Status", 130);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        actions.Controls.Add(undo);
        actions.Controls.Add(finish);
        actions.Controls.Add(keepLocal);
        actions.Controls.Add(refresh);
        var historyLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(8) };
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        historyLayout.Controls.Add(historyList);
        historyLayout.Controls.Add(actions);
        var historyPage = new TabPage("History");
        historyPage.Controls.Add(historyLayout);
        tabs.TabPages.Add(sessionsPage);
        tabs.TabPages.Add(historyPage);

        progressPanel.Controls.Add(progressHeading);
        progressPanel.Controls.Add(bar);
        progressPanel.Controls.Add(progressDetail);
        progressPanel.Controls.Add(progressStep);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(left, 0, 0);
        root.Controls.Add(tabs, 1, 0);
        root.Controls.Add(progressPanel, 0, 1);
        root.SetColumnSpan(progressPanel, 2);
        Controls.Add(root);

        accountList.DrawItem += DrawAccount;
        accountList.SelectedIndexChanged += (sender, e) => { if (filling) return; ticked.Clear(); FillDestinations(); FillSessions(); };
        search.TextChanged += (sender, e) => FillSessions();
        selectAll.Click += (sender, e) => ToggleVisible();
        sessionList.ItemChecked += (sender, e) => {
            if (filling) return;
            var key = ((Session)e.Item.Tag).Key;
            if (e.Item.Checked) ticked.Add(key); else ticked.Remove(key);
            DescribeMove();
        };
        destination.SelectedIndexChanged += (sender, e) => DescribeMove();
        move.Click += (sender, e) => MoveTicked();
        undo.Click += (sender, e) => {
            if (MessageBox.Show(this, "Undo the last move? Sessions return to the account they came from.", "Claude Transplant", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) Start(new[] { "undo", "--json" });
        };
        finish.Click += (sender, e) => Start(new[] { "finish", "--json" });
        keepLocal.Click += (sender, e) => {
            if (MessageBox.Show(this, "Keep the sessions already moved and drop the work still waiting?", "Claude Transplant", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) Start(new[] { "keep-local", "--json" });
        };
        refresh.Click += (sender, e) => Reload();
        ticker.Tick += (sender, e) => { if (progress != null) { progress.Refresh(clock.Elapsed.TotalSeconds); ShowProgress(); } };
        sessionList.Resize += (sender, e) => Fit(sessionList, 0);
        historyList.Resize += (sender, e) => Fit(historyList, 1);
        Shown += (sender, e) => { Fit(sessionList, 0); Fit(historyList, 1); Reload(); };
        FormClosing += (sender, e) => {
            if (running && MessageBox.Show(this, "An operation is running. Close anyway? It continues to completion and can be finished later.", "Claude Transplant", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) e.Cancel = true;
        };
    }

    static void Fit(ListView list, int flexible) {
        var fixedWidth = list.Columns.Cast<ColumnHeader>().Where(column => column.Index != flexible).Sum(column => column.Width);
        list.Columns[flexible].Width = Math.Max(120, list.ClientSize.Width - fixedWidth - SystemInformation.VerticalScrollBarWidth - 4);
    }

    static Icon Glyph() {
        using (var bitmap = new Bitmap(32, 32))
        using (var canvas = Graphics.FromImage(bitmap))
        using (var disc = new SolidBrush(Color.FromArgb(37, 99, 235)))
        using (var arrow = new Pen(Color.White, 3.2f) { EndCap = System.Drawing.Drawing2D.LineCap.ArrowAnchor }) {
            canvas.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            canvas.Clear(Color.Transparent);
            canvas.FillEllipse(disc, 1, 1, 30, 30);
            canvas.DrawLine(arrow, 8, 12, 23, 12);
            canvas.DrawLine(arrow, 24, 20, 9, 20);
            return Icon.FromHandle(bitmap.GetHicon());
        }
    }

    public static IEnumerable<string> Describe(List<Account> accounts) {
        if (accounts == null) return new[] { "Accounts could not be read" };
        if (accounts.Count == 0) return new[] { "No Claude Desktop accounts found" };
        return accounts.SelectMany(account => account.PendingSummary == null ? new[] { account.Summary } : new[] { account.Summary, "  " + account.PendingSummary });
    }

    Account Source { get { return accountList.SelectedItem as Account; } }

    List<Session> SourceSessions {
        get {
            var source = Source;
            var match = source == null ? null : sessionAccounts.FirstOrDefault(row => row.Selector == source.Selector);
            return match == null ? new List<Session>() : match.Sessions;
        }
    }

    List<string> TickedKeys { get { return SourceSessions.Select(session => session.Key).Where(key => ticked.Contains(key)).ToList(); } }

    void DrawAccount(object sender, DrawItemEventArgs e) {
        if (e.Index < 0) return;
        var account = (Account)accountList.Items[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        e.DrawBackground();
        var detail = Words.Sessions(account.Sessions ?? 0) + (account.Active ? " · signed in" : "") + (account.PendingSummary != null ? " · " + account.PendingSummary : "");
        using (var bold = new Font(e.Font, FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics, account.Label, bold, new Rectangle(e.Bounds.X + 6, e.Bounds.Y + 5, e.Bounds.Width - 10, 18), selected ? SystemColors.HighlightText : SystemColors.ControlText, TextFormatFlags.EndEllipsis | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, detail, e.Font, new Rectangle(e.Bounds.X + 6, e.Bounds.Y + 24, e.Bounds.Width - 10, 18), selected ? SystemColors.HighlightText : SystemColors.GrayText, TextFormatFlags.EndEllipsis | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }

    void Reload() {
        if (running) return;
        status.Text = "Loading";
        Run(new[] { "accounts", "--json" }, null, (code, output, error) => {
            var parsed = code == 0 ? Account.Parse(output) : null;
            if (parsed == null) { status.Text = "Accounts could not be read"; return; }
            Run(new[] { "sessions", "--json" }, null, (sessionsCode, sessionsOutput, sessionsError) => {
                Run(new[] { "history", "--json" }, null, (historyCode, historyOutput, historyError) => {
                    accounts = parsed;
                    sessionAccounts = sessionsCode == 0 ? SessionAccount.Parse(sessionsOutput) : new List<SessionAccount>();
                    history = historyCode == 0 ? PastMove.Parse(historyOutput) : new List<PastMove>();
                    FillAccounts();
                    FillHistory();
                    status.Text = accounts.Count == 0 ? "No Claude Desktop accounts found" : "";
                });
            });
        });
    }

    void FillAccounts() {
        var previous = Source == null ? null : Source.Selector;
        filling = true;
        accountList.BeginUpdate();
        accountList.Items.Clear();
        foreach (var account in accounts) accountList.Items.Add(account);
        accountList.EndUpdate();
        var keep = accounts.FindIndex(account => account.Selector == previous);
        var active = accounts.FindIndex(account => account.Active);
        var first = accounts.FindIndex(account => (account.Sessions ?? 0) > 0);
        accountList.SelectedIndex = accounts.Count == 0 ? -1 : keep >= 0 ? keep : active >= 0 ? active : Math.Max(0, first);
        filling = false;
        ticked.IntersectWith(SourceSessions.Select(session => session.Key));
        FillDestinations();
        FillSessions();
    }

    void FillDestinations() {
        var source = Source;
        var previous = destination.SelectedIndex >= 0 && destination.SelectedIndex < destinations.Count ? destinations[destination.SelectedIndex].Selector : null;
        destinations = accounts.Where(account => source == null || account.Selector != source.Selector).ToList();
        destination.Items.Clear();
        foreach (var account in destinations) destination.Items.Add(account.Summary);
        var keep = destinations.FindIndex(account => account.Selector == previous);
        var active = destinations.FindIndex(account => account.Active);
        var recent = destinations.Count == 0 ? -1 : Enumerable.Range(0, destinations.Count).OrderByDescending(index => destinations[index].ActiveAt ?? 0).First();
        destination.SelectedIndex = keep >= 0 ? keep : active >= 0 ? active : recent;
        DescribeMove();
    }

    void FillSessions() {
        var now = Words.Now();
        filling = true;
        sessionList.BeginUpdate();
        sessionList.Items.Clear();
        foreach (var session in Session.Matching(SourceSessions, search.Text)) {
            var item = new ListViewItem(new[] { session.DisplayTitle, session.Folder, Words.Ago(session.ActiveAt, now), session.State }) { Tag = session, Checked = ticked.Contains(session.Key) };
            sessionList.Items.Add(item);
        }
        sessionList.EndUpdate();
        filling = false;
        DescribeMove();
    }

    void ToggleVisible() {
        var visible = sessionList.Items.Cast<ListViewItem>().Select(item => ((Session)item.Tag).Key).ToList();
        if (visible.Count > 0 && visible.All(key => ticked.Contains(key))) foreach (var key in visible) ticked.Remove(key);
        else foreach (var key in visible) ticked.Add(key);
        FillSessions();
    }

    void DescribeMove() {
        var source = Source;
        var chosen = TickedKeys.Count;
        var target = destination.SelectedIndex >= 0 && destination.SelectedIndex < destinations.Count ? destinations[destination.SelectedIndex] : null;
        var visible = sessionList.Items.Cast<ListViewItem>().Select(item => ((Session)item.Tag).Key).ToList();
        selectAll.Text = visible.Count > 0 && visible.All(key => ticked.Contains(key)) ? "Clear" : "Select all";
        selectAll.Enabled = !running && visible.Count > 0;
        if (source == null || destinations.Count == 0) summary.Text = "Two accounts are needed to move sessions";
        else if (chosen == 0) summary.Text = "Tick the sessions to move";
        else if (target == null) summary.Text = "Choose the account to move to";
        else summary.Text = "Moves " + Words.Sessions(chosen) + " from " + source.Label + " to " + target.Label;
        move.Text = chosen > 0 && target != null ? "Move " + Words.Sessions(chosen) : "Move";
        move.Enabled = !running && chosen > 0 && target != null;
    }

    void FillHistory() {
        var now = Words.Now();
        historyList.BeginUpdate();
        historyList.Items.Clear();
        foreach (var past in history) historyList.Items.Add(new ListViewItem(new[] { Words.Ago(past.StartedAt, now), past.From, past.To, Words.Sessions(past.Moved), past.Status }));
        historyList.EndUpdate();
        EnableActions();
    }

    void EnableActions() {
        var waiting = accounts.Any(account => account.Pending != null) || history.Any(past => past.Latest && past.Open);
        undo.Enabled = !running && history.Count > 0;
        finish.Enabled = !running && waiting;
        keepLocal.Enabled = !running && waiting;
        refresh.Enabled = !running;
        accountList.Enabled = !running;
        sessionList.Enabled = !running;
        destination.Enabled = !running;
        search.Enabled = !running;
        DescribeMove();
    }

    void MoveTicked() {
        var source = Source;
        var target = destination.SelectedIndex >= 0 ? destinations[destination.SelectedIndex] : null;
        if (source == null || target == null) return;
        var args = MoveRequest.Arguments(source.Selector, target.Selector, TickedKeys, SourceSessions.Count);
        if (args.Sum(arg => arg.Length + 3) > 28000) {
            MessageBox.Show(this, "That is too many separate sessions for one move. Tick fewer, or use Select all with an empty search to move the whole account.", "Claude Transplant", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Start(args.ToArray());
    }

    void Start(string[] args) {
        operationArgs = args;
        approvalAttempted = false;
        Launch(args);
    }

    void Launch(string[] args) {
        running = true;
        plan = null;
        done = null;
        failure = null;
        progressTitle = args[0] == "undo" ? "Undoing the last move" : args[0] == "finish" ? "Finishing the move" : args[0] == "keep-local" ? "Keeping sessions local" : "Moving sessions";
        progress = new ProgressState(clock.Elapsed.TotalSeconds);
        EnableActions();
        ShowProgress();
        ticker.Start();
        Run(args, Receive, (code, output, error) => Finished(code, error));
    }

    string ProgressHeading {
        get {
            if (progress == null || !progress.Finished) return progressTitle;
            var operation = operationArgs != null ? operationArgs[0] : null;
            var noun = operation == "undo" ? "Undo" : operation == "keep-local" ? "Keep local" : "Move";
            return noun + (progress.Failed ? " stopped" : " finished");
        }
    }

    void ShowProgress() {
        if (progress == null) return;
        progressPanel.Visible = true;
        progressHeading.Text = ProgressHeading;
        bar.Value = Math.Max(0, Math.Min(100, progress.Percent));
        progressDetail.Text = progress.Detail;
        progressStep.Text = progress.Step;
    }

    void Receive(string line) {
        var row = Json.Parse(line) as IDictionary<string, object>;
        if (row == null) return;
        if (Json.Flag(row, "plan")) plan = row;
        else if (Json.Flag(row, "done")) done = row;
        else if (Json.Text(row, "stage") != null && Json.Flag(row, "live")) {
            if (progress != null) progress.Apply(row, clock.Elapsed.TotalSeconds);
            ShowProgress();
        }
        else if (Json.Text(row, "error") != null || Json.Text(row, "reason") != null) failure = row;
    }

    void Finished(int code, string error) {
        ticker.Stop();
        if (plan != null && code == 0) {
            if (approvalAttempted) Settle(false, "Open Claude sessions changed before the restart. Try again.");
            else Confirm(plan);
            return;
        }
        var problem = code != 0 || done != null && !ProgressState.Succeeded(done);
        Settle(!problem, Outcome(code, error));
    }

    void Settle(bool ok, string outcome) {
        running = false;
        if (progress != null) progress.Finish(ok, outcome);
        ShowProgress();
        if (ok) ticked.Clear();
        EnableActions();
        Reload();
    }

    string Outcome(int code, string error) {
        if (code != 0 && Json.Text(done, "note") == null && Json.Text(done, "reason") == null) {
            var detail = Json.Text(failure, "error") ?? Json.Text(failure, "reason");
            if (detail != null) return detail;
            var lines = (error ?? "").Split('\n').Select(text => text.Trim()).Where(text => text.Length > 0 && !text.Contains("ExperimentalWarning") && !text.Contains("--trace-warnings")).ToArray();
            return lines.Length > 0 ? lines.Last() : "The operation failed";
        }
        return ProgressState.Summary(done, operationArgs != null ? operationArgs[0] : null);
    }

    void Confirm(IDictionary<string, object> restart) {
        var token = Json.Text(restart, "token");
        if (token == null) { Settle(false, "The restart plan is missing its approval token."); return; }
        var kind = Json.Text(restart, "kind");
        var reversing = kind == "undo" || Json.Flag(restart, "undoRecovery");
        var held = Json.Number(restart, "heldCount");
        var title = reversing ? "Restart Claude to finish Undo?" : held.HasValue && held.Value > 0 ? "Restart Claude to move " + Words.Sessions(held.Value) + "?" : "Restart Claude to finish the move?";
        var names = Json.List(restart, "affected").OfType<IDictionary<string, object>>().Select(row => Json.Text(row, "title") ?? "An open Claude chat").Distinct().ToArray();
        var body = "Claude will close, including Chat, Cowork and background commands, and stay closed while Claude Transplant " + (reversing ? "finishes Undo" : "moves the open sessions") + ". Then it reopens Claude.\r\n\r\nThese open chats will stop:\r\n" + (names.Length == 0 ? "No Code chats are open." : String.Join("\r\n", names));
        var choices = kind == "move" ? new[] { "Restart and move", "Move the others only", "Cancel" } : new[] { reversing ? "Restart and undo" : "Restart and finish", "Cancel" };
        var choice = PromptForm.Ask(title, body, choices);
        if (choice == 0) {
            approvalAttempted = true;
            Launch(operationArgs.Concat(new[] { "--restart-approved", token }).ToArray());
        }
        else if (kind == "move" && choice == 1) Launch(operationArgs.Concat(new[] { "--move-only" }).ToArray());
        else Settle(false, "Restart cancelled. Nothing that is open was moved.");
    }

    void Run(string[] args, Action<string> line, Action<int, string, string> exited) {
        var start = new ProcessStartInfo(config.Node, String.Join(" ", config.NodeArgs.Concat(new[] { config.Script }).Concat(args).Select(Quote))) {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        var output = new StringBuilder();
        var error = new StringBuilder();
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (sender, e) => {
            if (e.Data == null) return;
            lock (output) output.AppendLine(e.Data);
            if (line != null && IsHandleCreated) BeginInvoke(line, e.Data);
        };
        process.ErrorDataReceived += (sender, e) => { if (e.Data != null) lock (error) error.AppendLine(e.Data); };
        process.Exited += (sender, e) => {
            process.WaitForExit();
            if (IsHandleCreated) BeginInvoke(exited, process.ExitCode, output.ToString(), error.ToString());
        };
        try {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception exception) {
            exited(-1, "", exception.Message);
        }
    }

    static string Quote(string arg) {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
        var quoted = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in arg) {
            if (c == '\\') { slashes++; continue; }
            quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            quoted.Append(c);
            slashes = 0;
        }
        quoted.Append('\\', slashes * 2);
        quoted.Append('"');
        return quoted.ToString();
    }
}

class MoveProgress {
    static readonly string[] Phases = { "prepare", "cloudScan", "close", "rescan", "move", "verify", "retire", "finalize", "reopen", "cloud" };
    static readonly Dictionary<string, double> Costs = new Dictionary<string, double> {
        { "prepare", 0.004 }, { "cloudScan", 1 }, { "close", 2 }, { "rescan", 0.001 }, { "move", 0.0015 }, { "verify", 0.0003 }, { "retire", 0.0002 }, { "finalize", 0.0015 }, { "reopen", 1 }, { "cloud", 1 }
    };
    static readonly HashSet<string> Scaled = new HashSet<string> { "prepare", "rescan", "move", "verify", "retire", "finalize" };
    readonly HashSet<string> skipped = new HashSet<string>();
    string phase = "prepare";
    double started;
    int sessions;
    bool hasProgress;
    int? completed;
    int? total;
    double value;
    bool restarting;
    int? remainingSessions;

    public MoveProgress(double now) { started = now; }

    public int Percent { get { return Math.Min(99, (int)(value * 100)); } }

    public string Detail {
        get {
            if (!remainingSessions.HasValue || remainingSessions.Value == 0) return Percent + "%";
            return Percent + "% · " + remainingSessions.Value + (remainingSessions.Value == 1 ? " session" : " sessions") + " left";
        }
    }

    double Units(string key) { return Scaled.Contains(key) ? Math.Max(1, sessions) : 1; }

    double Duration(string key) {
        double cost;
        return skipped.Contains(key) ? 0 : (Costs.TryGetValue(key, out cost) ? cost : 1) * Units(key);
    }

    public void Sessions(int sessionTotal, int remaining) { remainingSessions = Math.Min(sessionTotal, Math.Max(0, remaining)); }

    public bool Update(string stage, int? count, int? size, bool preparatory, double now) {
        if (stage == "desktop" && !preparatory) restarting = true;
        string mapped;
        switch (stage) {
            case "scan": mapped = restarting ? "rescan" : "prepare"; break;
            case "cloud scan": mapped = restarting || Array.IndexOf(Phases, phase) >= 4 ? "cloud" : "cloudScan"; break;
            case "desktop": mapped = "close"; break;
            case "reopen": mapped = "reopen"; break;
            case "move": mapped = "move"; break;
            case "verify": case "retire": case "finalize": mapped = stage; break;
            case "cloud": mapped = "cloud"; break;
            default: return false;
        }
        var next = preparatory ? "cloudScan" : mapped;
        int index = Array.IndexOf(Phases, next), previous = Array.IndexOf(Phases, phase);
        if (index < previous) return false;
        if (next == "move" && !restarting) { skipped.Add("close"); skipped.Add("rescan"); skipped.Add("reopen"); }
        if (size == 0) {
            if (index > previous || !hasProgress) skipped.Add(next);
            Refresh(now);
            return true;
        }
        skipped.Remove(next);
        if (next != phase) {
            if (!hasProgress) skipped.Add(phase);
            for (var missing = previous + 1; missing < index; missing++) skipped.Add(Phases[missing]);
            phase = next;
            started = now;
        }
        hasProgress = true;
        if (Scaled.Contains(next) && size.HasValue) sessions = Math.Max(sessions, size.Value);
        completed = count;
        total = size;
        Refresh(now);
        return true;
    }

    public void Refresh(double now) {
        var elapsed = Math.Max(0, now - started);
        var fraction = completed.HasValue && total.HasValue && total.Value > 0
            ? Math.Min(1, (double)completed.Value / total.Value)
            : Math.Min(0.95, elapsed / Math.Max(0.1, elapsed + Duration(phase)));
        var index = Array.IndexOf(Phases, phase);
        var before = Phases.Take(index).Sum(key => Duration(key));
        var remaining = Phases.Sum(key => Duration(key));
        value = Math.Max(value, Math.Min(0.99, (before + Duration(phase) * fraction) / Math.Max(0.1, remaining)));
    }
}

class ProgressState {
    static readonly Dictionary<string, string> StepNames = new Dictionary<string, string> {
        { "scan", "Checking sessions" }, { "cloud scan", "Checking Remote Control copies" }, { "move", "Moving sessions" }, { "verify", "Verifying history" },
        { "retire", "Retiring old records" }, { "finalize", "Finishing up" }, { "cloud", "Cleaning up Remote Control copies" }
    };
    readonly MoveProgress progress;
    public string Step = "Starting";
    public string Outcome;
    public bool Finished;
    public bool Failed;

    public ProgressState(double now) { progress = new MoveProgress(now); }

    public int Percent { get { return Finished && !Failed ? 100 : progress.Percent; } }
    public string Detail { get { return Outcome ?? progress.Detail; } }

    public void Refresh(double now) { if (!Finished) progress.Refresh(now); }

    public void Apply(IDictionary<string, object> row, double now) {
        var stage = Json.Text(row, "stage");
        if (stage == null || !Json.Flag(row, "live") || Finished) return;
        if (stage == "sessions") {
            var sessionTotal = Json.Number(row, "sessionTotal");
            var remaining = Json.Number(row, "remainingCount");
            if (sessionTotal.HasValue && remaining.HasValue) progress.Sessions(sessionTotal.Value, remaining.Value);
            return;
        }
        var completed = Json.Number(row, "completed");
        var total = Json.Number(row, "total");
        var accepted = progress.Update(stage, completed, total, Json.Flag(row, "preparatory"), now);
        string name;
        if (!StepNames.TryGetValue(stage, out name)) name = Json.Text(row, "text");
        if (name == null || !accepted && stage != "rollback" && stage != "recovery") return;
        Step = completed.HasValue && total.HasValue && total.Value > 0 ? name + " " + completed.Value + "/" + total.Value : name;
    }

    public void Finish(bool ok, string outcome) {
        Finished = true;
        Failed = !ok;
        Outcome = outcome;
        Step = ok ? "Done" : "Stopped";
    }

    public static bool Succeeded(IDictionary<string, object> done) {
        return done != null && (!done.ContainsKey("ok") || Json.Flag(done, "ok"));
    }

    public static string Summary(IDictionary<string, object> done, string operation) {
        var note = Json.Text(done, "note") ?? Json.Text(done, "reason");
        if (note != null) return note;
        if (Json.Flag(done, "nothing")) return "Nothing to move";
        var moved = Json.Number(Json.Row(done, "summary"), "moved") ?? Json.Number(done, "moved");
        var left = (Json.Number(done, "cloudLeft") ?? 0) > 0 ? ". Remote Control copies stay in the old account because Claude was running." : "";
        if (moved.HasValue) return moved.Value + (moved.Value == 1 ? " session moved" : " sessions moved") + left;
        return (operation == "undo" ? "Undo finished" : "Finished") + left;
    }
}

static class MovePlan {
    public static int DefaultDestination(List<Account> accounts) {
        var active = accounts.FindIndex(account => account.Active);
        if (active < 0) return -1;
        return Enumerable.Range(0, accounts.Count).Where(index => index != active)
            .OrderByDescending(index => accounts[index].ActiveAt ?? 0).DefaultIfEmpty(-1).First();
    }

    public static List<int> DefaultSources(List<Account> accounts, int destination) {
        if (destination < 0) return new List<int>();
        return Enumerable.Range(0, accounts.Count).Where(index => index != destination && (accounts[index].Sessions ?? 0) > 0).ToList();
    }

    static int Count(List<Account> accounts, IEnumerable<int> sources) { return sources.Sum(index => accounts[index].Sessions ?? 0); }

    static string Sessions(int count) { return count + (count == 1 ? " session" : " sessions"); }

    public static string Summary(List<Account> accounts, int destination, List<int> sources) {
        if (destination < 0) return "Choose the account to move sessions to";
        if (sources.Count == 0) return "Check the accounts to move sessions from";
        var origin = sources.Count == 1 ? accounts[sources[0]].Label : sources.Count + " accounts";
        return "Moves " + Sessions(Count(accounts, sources)) + " from " + origin + " to " + accounts[destination].Label;
    }

    public static string ButtonText(List<Account> accounts, int destination, List<int> sources) {
        return destination < 0 || sources.Count == 0 ? "Move" : "Move " + Sessions(Count(accounts, sources));
    }
}

class PromptForm : Form {
    int choice = -1;

    PromptForm(string title, string body, string[] choices) {
        Text = "Claude Transplant";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(500, 320);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading = new Label { Text = title, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };
        heading.Font = new Font(heading.Font.FontFamily, heading.Font.Size + 2, FontStyle.Bold);
        layout.Controls.Add(heading);
        layout.Controls.Add(new TextBox { Text = body, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = SystemColors.Control });
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        for (var index = choices.Length - 1; index >= 0; index--) {
            var picked = index;
            var button = new Button { Text = choices[index], AutoSize = true };
            button.Click += (sender, e) => { choice = picked; Close(); };
            buttons.Controls.Add(button);
            if (index == choices.Length - 1) CancelButton = button;
        }
        layout.Controls.Add(buttons);
        Controls.Add(layout);
    }

    public static int Ask(string title, string body, string[] choices) {
        using (var form = new PromptForm(title, body, choices)) {
            form.ShowDialog();
            return form.choice;
        }
    }
}
