using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AirportSignStudio
{
    internal sealed class ProjectCatalog
    {
        readonly string path;
        readonly List<string> recent = new List<string>();
        public string Folder { get; private set; } = "";
        public string SaveError { get; private set; } = "";

        public ProjectCatalog(string path)
        {
            this.path = path;
            try
            {
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path);
                Folder = lines.FirstOrDefault() ?? "";
                recent.AddRange(lines.Skip(1).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).Take(20));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { SaveError = error.Message; }
        }

        public string[] RecentProjects() => recent.Where(File.Exists).ToArray();

        public void Remember(string project)
        {
            project = Path.GetFullPath(project);
            recent.RemoveAll(previous => StringComparer.OrdinalIgnoreCase.Equals(previous, project));
            recent.Insert(0, project);
            if (recent.Count > 20) recent.RemoveAt(20);
            Save();
        }

        public void SelectFolder(string folder)
        {
            Folder = Path.GetFullPath(folder);
            Save();
        }

        public static string[] FindProjects(string folder)
        {
            if (!Directory.Exists(folder)) return Array.Empty<string>();
            return Directory.EnumerateFiles(folder, "*.assproj", new EnumerationOptions
                { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                ProjectStore.AtomicFile(path, temp => File.WriteAllLines(temp, new[] { Folder }.Concat(recent)));
                SaveError = "";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { SaveError = error.Message; }
        }
    }

    internal sealed class ProjectLauncher : DpiForm
    {
        readonly SignEngine engine;
        readonly ProjectCatalog catalog = new ProjectCatalog(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirportSignStudio", "projects.txt"));
        readonly ListView projects = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
            HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, Activation = ItemActivation.OneClick,
            AccessibleName = "工程列表" };
        readonly Label detail = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        int refresh;

        public ProjectLauncher(SignEngine engine)
        {
            this.engine = engine;
            Text = "工程列表 · Airport Sign Studio";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(870, 530); MinimumSize = new Size(640, 360); StartPosition = FormStartPosition.CenterScreen;

            TableLayoutPanel body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(24, 18, 24, 14) };
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
            Label title = new Label { Text = "工程", AutoSize = true, Font = DpiLayout.Font(this, 20, FontStyle.Bold), Margin = new Padding(0) };
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
            Button newProject = new StudioButton { Text = "新建工程", Size = new Size(100, 35), Primary = true };
            Button openFile = new StudioButton { Text = "打开文件…", Size = new Size(105, 35), Quiet = true };
            Button folder = new StudioButton { Text = "选择工程文件夹…", Size = new Size(151, 35), Quiet = true, IconKind = StudioIcon.Folder };
            actions.Controls.AddRange(new Control[] { newProject, openFile, folder });
            projects.Columns.Add("工程", 210); projects.Columns.Add("位置", 590);
            projects.Resize += delegate
            {
                int width = projects.ClientSize.Width;
                if (width <= 0) return;
                projects.Columns[0].Width = width / 3;
                projects.Columns[1].Width = Math.Max(0, width - projects.Columns[0].Width - SystemInformation.VerticalScrollBarWidth - 2);
            };
            body.Controls.Add(title, 0, 0); body.Controls.Add(actions, 0, 1);
            body.Controls.Add(projects, 0, 2); body.Controls.Add(detail, 0, 3);
            Controls.Add(body);

            Shown += async delegate { await RefreshProjects(); };
            newProject.Click += async delegate { await EnterProject(new AtlasBook(new AtlasWorkspace())); };
            openFile.Click += async delegate
            {
                using OpenFileDialog open = new OpenFileDialog { Filter = "机场标志工程|*.assproj", Title = "打开工程" };
                if (open.ShowDialog(this) == DialogResult.OK) await OpenProject(open.FileName);
            };
            folder.Click += async delegate
            {
                using FolderBrowserDialog picker = new FolderBrowserDialog
                { Description = "选择包含 .assproj 工程的文件夹", SelectedPath = catalog.Folder, ShowNewFolderButton = false };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                catalog.SelectFolder(picker.SelectedPath);
                await RefreshProjects();
            };
            projects.ItemActivate += async delegate
            {
                if (projects.SelectedItems.Count == 1) await OpenProject((string)projects.SelectedItems[0].Tag);
            };
            CompleteLayout();
        }

        async Task OpenProject(string path)
        {
            AtlasBook book;
            try { book = AtlasBook.Load(path); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException || error is ArgumentException || error is System.Xml.XmlException)
            {
                MessageBox.Show(this, error.Message, "工程读取失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                await RefreshProjects();
                return;
            }
            catalog.Remember(book.ProjectPath);
            await EnterProject(book);
        }

        async Task EnterProject(AtlasBook book)
        {
            using (AtlasForm editor = new AtlasForm(engine, book, catalog) { StartPosition = FormStartPosition.CenterScreen })
            {
                Hide();
                try { editor.ShowDialog(this); }
                finally { Show(); Activate(); }
            }
            await RefreshProjects();
        }

        async Task RefreshProjects()
        {
            int version = ++refresh;
            string folder = catalog.Folder;
            string[] recent = catalog.RecentProjects();
            SetRows(recent, Array.Empty<string>());
            if (folder.Length == 0)
            {
                detail.Text = recent.Length == 0 ? "新建工程，或选择已有工程的文件夹。" : "最近打开的工程";
                return;
            }
            detail.Text = "正在查找工程 · " + folder;
            string[] found;
            string errorMessage = "";
            try { found = await Task.Run(() => ProjectCatalog.FindProjects(folder)); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            { found = Array.Empty<string>(); errorMessage = error.Message; }
            if (IsDisposed || version != refresh) return;
            SetRows(recent, found);
            detail.Text = catalog.SaveError.Length > 0 ? "工程列表保存失败 · " + catalog.SaveError :
                errorMessage.Length > 0 ? "工程文件夹读取失败 · " + errorMessage : found.Length + " 个工程 · " + folder;
        }

        void SetRows(string[] recent, string[] discovered)
        {
            projects.BeginUpdate();
            try
            {
                projects.Items.Clear(); projects.Groups.Clear();
                ListViewGroup recentGroup = new ListViewGroup("最近打开"), folderGroup = new ListViewGroup("工程文件夹");
                projects.Groups.AddRange(new[] { recentGroup, folderGroup });
                foreach (string path in recent) AddRow(path, recentGroup);
                foreach (string path in discovered.Except(recent, StringComparer.OrdinalIgnoreCase)) AddRow(path, folderGroup);
            }
            finally { projects.EndUpdate(); }
        }

        void AddRow(string path, ListViewGroup group)
        {
            ListViewItem item = new ListViewItem(Path.GetFileNameWithoutExtension(path), group) { Tag = path };
            item.SubItems.Add(Path.GetDirectoryName(path));
            projects.Items.Add(item);
        }
    }
}
