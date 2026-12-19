using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Models;
using OpenSubtitlesDownloader.Services;

namespace OpenSubtitlesDownloader;

public partial class MainForm : Form
{
    private static readonly string[] Languages = { "pt-BR", "pt-PT", "en", "es", "fr", "it", "de" };

    private static class Theme
    {
        public static readonly Color Background = Color.FromArgb(24, 24, 26);
        public static readonly Color Surface = Color.FromArgb(32, 32, 36);
        public static readonly Color SurfaceHigh = Color.FromArgb(39, 39, 42);
        public static readonly Color Border = Color.FromArgb(63, 63, 70);
        public static readonly Color BorderHover = Color.FromArgb(82, 82, 91);
        public static readonly Color Text = Color.FromArgb(244, 244, 245);
        public static readonly Color TextMuted = Color.FromArgb(161, 161, 170);
        public static readonly Color TextDim = Color.FromArgb(113, 113, 122);
        public static readonly Color Accent = Color.FromArgb(79, 70, 229);
        public static readonly Color AccentHover = Color.FromArgb(99, 102, 241);
        public static readonly Color AccentText = Color.FromArgb(165, 180, 252);
        public static readonly Color Success = Color.FromArgb(74, 222, 128);
        public static readonly Color Warning = Color.FromArgb(251, 191, 36);
        public static readonly Color WarningButton = Color.FromArgb(180, 83, 9);
        public static readonly Color WarningButtonHover = Color.FromArgb(217, 119, 6);
        public static readonly Color Danger = Color.FromArgb(248, 113, 113);
        public static readonly Color DangerButton = Color.FromArgb(185, 28, 28);
        public static readonly Color DangerButtonHover = Color.FromArgb(220, 38, 38);
    }

    private enum FileStatus
    {
        Pending,
        Searching,
        Found,
        NotFound,
        NoSubMarker,
        Exists,
        Downloaded,
        Error
    }

    private sealed class FileItem
    {
        public string Path { get; init; } = string.Empty;
        public string Folder { get; init; } = string.Empty;
        public FileStatus Status { get; set; } = FileStatus.Pending;
        public int Count { get; set; }
        public string? ResultLanguage { get; set; }
        public string FileName => System.IO.Path.GetFileName(Path);
        public override string ToString() => FileName;
    }

    private readonly SubtitleDownloaderService _downloader;
    private readonly ILogger<MainForm> _logger;
    private readonly IConfiguration _config;

    private readonly Dictionary<string, List<SubtitleData>> _searchResults = new();
    // Selected FileIds per video file path
    private readonly Dictionary<string, HashSet<int>> _selectedSubtitlesPerFile = new();

    private CancellationTokenSource? _searchCts;
    private bool _busy;
    private bool _populatingGrid;

    private readonly Font _fontRegular = new("Segoe UI", 9.5f);
    private readonly Font _fontBold = new("Segoe UI", 9.5f, FontStyle.Bold);
    private readonly Font _fontSmall = new("Segoe UI", 8.5f);
    private readonly Font _fontHeader = new("Segoe UI", 8.5f, FontStyle.Bold);

    private TextBox txtPath = null!;
    private Button btnBrowse = null!;
    private Button btnScan = null!;
    private Button btnClearNoSub = null!;
    private Button btnClearSubs = null!;
    private ComboBox cmbLanguage = null!;
    private ComboBox cmbHearingImpaired = null!;
    private ListBox lstFiles = null!;
    private Label lblFilesHeader = null!;
    private Label lblSubtitlesHeader = null!;
    private Label lblEmptyState = null!;
    private DataGridView dgvSubtitles = null!;
    private Button btnDownload = null!;
    private Button btnSelectAll = null!;
    private Button btnSelectNone = null!;
    private Label lblSelection = null!;
    private StatusStrip statusStrip = null!;
    private ToolStripStatusLabel lblStatus = null!;
    private ToolStripProgressBar progressBar = null!;
    private SplitContainer splitContainer = null!;
    private ContextMenuStrip fileMenu = null!;
    private ToolStripMenuItem mnuRetry = null!;
    private ToolStripMenuItem mnuOpenFolder = null!;
    private readonly ToolTip _toolTip = new() { InitialDelay = 400 };

    public MainForm(SubtitleDownloaderService downloader, ILogger<MainForm> logger, IConfiguration config)
    {
        _downloader = downloader;
        _logger = logger;
        _config = config;
        InitializeComponent();

        string defaultPath = _config["OpenSubtitles:DefaultPath"] ?? "";
        if (Directory.Exists(defaultPath))
        {
            txtPath.Text = defaultPath;
        }

        string configLanguage = _config["OpenSubtitles:Language"] ?? "pt-BR";
        int langIndex = Array.FindIndex(Languages, l => l.Equals(configLanguage, StringComparison.OrdinalIgnoreCase));
        cmbLanguage.SelectedIndex = langIndex >= 0 ? langIndex : 0;

        cmbHearingImpaired.SelectedIndex = (int)_downloader.HearingImpairedPreference;
        cmbHearingImpaired.SelectedIndexChanged += CmbHearingImpaired_SelectedIndexChanged;

        UpdateSubtitlesPane();
        UpdateSummary();
    }

    #region Layout

    private void InitializeComponent()
    {
        Text = "OpenSubtitles Downloader";
        Size = new Size(1280, 760);
        MinimumSize = new Size(1000, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = _fontRegular;
        AllowDrop = true;
        DragEnter += Form_DragEnter;
        DragDrop += Form_DragDrop;

        // ---------- Top toolbar ----------
        var topBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 58,
            Padding = new Padding(12, 12, 12, 8),
            ColumnCount = 10,
            RowCount = 1,
            BackColor = Theme.Background
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // label
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));  // path
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // browse
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // label
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // language
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // label
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // hearing impaired
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // scan
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // clear .nosub
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));       // clear subtitles
        topBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        txtPath = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Theme.SurfaceHigh,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 10f),
            Margin = new Padding(6, 0, 6, 0),
            PlaceholderText = "Pasta com os vídeos (ou arraste uma pasta para a janela)"
        };
        txtPath.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                BtnScan_Click(s, e);
            }
        };

        btnBrowse = CreateButton("Procurar…", 96, Theme.Border, Theme.Text, Theme.BorderHover);
        btnBrowse.Click += BtnBrowse_Click;

        cmbLanguage = new ComboBox
        {
            Anchor = AnchorStyles.Left,
            Width = 80,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.SurfaceHigh,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = _fontRegular,
            Margin = new Padding(6, 0, 12, 0)
        };
        cmbLanguage.Items.AddRange(Languages);
        cmbLanguage.SelectedIndexChanged += CmbLanguage_SelectedIndexChanged;

        // Item order follows HearingImpairedPreference (Avoid, Neutral, Prefer)
        cmbHearingImpaired = new ComboBox
        {
            Anchor = AnchorStyles.Left,
            Width = 100,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.SurfaceHigh,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = _fontRegular,
            Margin = new Padding(6, 0, 12, 0)
        };
        cmbHearingImpaired.Items.AddRange(new object[] { "Evitar", "Indiferente", "Preferir" });
        _toolTip.SetToolTip(cmbHearingImpaired,
            "Legendas para deficientes auditivos (HI/SDH, com descrição de sons):\n" +
            "Evitar = −5 pontos, Indiferente = 0, Preferir = +5 pontos.\n" +
            "Vale para as próximas buscas.");

        btnScan = CreateButton("Buscar legendas", 150, Theme.Accent, Color.White, Theme.AccentHover);
        btnScan.Click += BtnScan_Click;

        btnClearNoSub = CreateButton("Limpar .nosub", 130, Theme.WarningButton, Color.White, Theme.WarningButtonHover);
        btnClearNoSub.Click += BtnClearNoSub_Click;

        btnClearSubs = CreateButton("Apagar legendas", 136, Theme.DangerButton, Color.White, Theme.DangerButtonHover);
        btnClearSubs.Click += BtnClearSubs_Click;

        _toolTip.SetToolTip(btnScan, "Procura legendas para todos os vídeos da pasta e subpastas (Enter)");
        _toolTip.SetToolTip(btnClearNoSub,
            "Remove os marcadores .nosub (gravados quando nenhuma legenda foi encontrada)\n" +
            "e busca novamente esses vídeos.");
        _toolTip.SetToolTip(btnClearSubs, "Apaga TODAS as legendas .srt e marcadores .nosub da pasta e subpastas");

        topBar.Controls.Add(CreateLabel("Pasta"), 0, 0);
        topBar.Controls.Add(txtPath, 1, 0);
        topBar.Controls.Add(btnBrowse, 2, 0);
        topBar.Controls.Add(CreateLabel("Idioma"), 3, 0);
        topBar.Controls.Add(cmbLanguage, 4, 0);
        topBar.Controls.Add(CreateLabel("HI"), 5, 0);
        topBar.Controls.Add(cmbHearingImpaired, 6, 0);
        topBar.Controls.Add(btnScan, 7, 0);
        topBar.Controls.Add(btnClearNoSub, 8, 0);
        topBar.Controls.Add(btnClearSubs, 9, 0);

        // ---------- Bottom bar ----------
        var bottomBar = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 56,
            Padding = new Padding(12, 8, 12, 10),
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Theme.Background
        };
        bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottomBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        btnSelectAll = CreateButton("Marcar todas", 120, Theme.Border, Theme.Text, Theme.BorderHover);
        btnSelectAll.Click += (s, e) => SetAllChecks(true);
        btnSelectNone = CreateButton("Desmarcar todas", 130, Theme.Border, Theme.Text, Theme.BorderHover);
        btnSelectNone.Click += (s, e) => SetAllChecks(false);
        _toolTip.SetToolTip(btnSelectAll, "Marca todas as legendas do vídeo selecionado");
        _toolTip.SetToolTip(btnSelectNone, "Desmarca todas as legendas do vídeo selecionado");

        lblSelection = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Theme.TextMuted,
            Margin = new Padding(16, 0, 0, 0)
        };

        btnDownload = CreateButton("Baixar selecionadas", 190, Theme.Accent, Color.White, Theme.AccentHover);
        btnDownload.Click += BtnDownload_Click;

        bottomBar.Controls.Add(btnSelectAll, 0, 0);
        bottomBar.Controls.Add(btnSelectNone, 1, 0);
        bottomBar.Controls.Add(lblSelection, 2, 0);
        bottomBar.Controls.Add(btnDownload, 3, 0);

        // ---------- Status bar ----------
        statusStrip = new StatusStrip
        {
            BackColor = Theme.Surface,
            ForeColor = Theme.TextMuted,
            Font = new Font("Segoe UI", 9f),
            SizingGrip = false,
            Renderer = new DarkMenuRenderer()
        };
        lblStatus = new ToolStripStatusLabel { Text = "Pronto", ForeColor = Theme.TextMuted, Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        progressBar = new ToolStripProgressBar { Visible = false, Size = new Size(220, 14), Style = ProgressBarStyle.Continuous };
        statusStrip.Items.Add(lblStatus);
        statusStrip.Items.Add(progressBar);

        // ---------- Split view ----------
        splitContainer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            SplitterWidth = 2,
            BackColor = Theme.SurfaceHigh
        };
        splitContainer.Panel1.BackColor = Theme.Background;
        splitContainer.Panel2.BackColor = Theme.Background;

        // Left: video list
        lstFiles = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            BackColor = Theme.Background,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 48
        };
        lstFiles.SelectedIndexChanged += (s, e) => UpdateSubtitlesPane();
        lstFiles.DrawItem += LstFiles_DrawItem;
        lstFiles.MouseDown += LstFiles_MouseDown;
        lstFiles.DoubleClick += LstFiles_DoubleClick;
        lstFiles.Resize += (s, e) => lstFiles.Invalidate();

        fileMenu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, Font = _fontRegular };
        mnuRetry = new ToolStripMenuItem("Buscar novamente", null, (s, e) => RetrySelected()) { ForeColor = Theme.Text };
        mnuOpenFolder = new ToolStripMenuItem("Abrir pasta no Explorer", null, (s, e) => OpenSelectedFolder()) { ForeColor = Theme.Text };
        fileMenu.Items.Add(mnuRetry);
        fileMenu.Items.Add(mnuOpenFolder);
        fileMenu.Opening += (s, e) =>
        {
            if (lstFiles.SelectedItem is not FileItem) { e.Cancel = true; return; }
            mnuRetry.Enabled = !_busy;
        };
        lstFiles.ContextMenuStrip = fileMenu;

        lblFilesHeader = CreateHeader("VÍDEOS");
        splitContainer.Panel1.Controls.Add(lstFiles);
        splitContainer.Panel1.Controls.Add(lblFilesHeader);

        // Right: subtitles grid
        dgvSubtitles = CreateGrid();
        lblEmptyState = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Theme.TextMuted,
            Font = new Font("Segoe UI", 10.5f),
            Padding = new Padding(40)
        };
        lblSubtitlesHeader = CreateHeader("LEGENDAS");
        splitContainer.Panel2.Controls.Add(dgvSubtitles);
        splitContainer.Panel2.Controls.Add(lblEmptyState);
        splitContainer.Panel2.Controls.Add(lblSubtitlesHeader);

        Controls.Add(splitContainer);
        Controls.Add(topBar);
        Controls.Add(bottomBar);
        Controls.Add(statusStrip);

        // Min sizes and splitter position can only be applied once the container has its real width
        Shown += (s, e) =>
        {
            splitContainer.Panel1MinSize = 260;
            splitContainer.Panel2MinSize = 400;
            splitContainer.SplitterDistance = 400;
        };
    }

    private DataGridView CreateGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AutoGenerateColumns = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            RowHeadersVisible = false,
            BackgroundColor = Theme.Background,
            GridColor = Theme.SurfaceHigh,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            EnableHeadersVisualStyles = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            ShowCellToolTips = true
        };

        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Surface;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextMuted;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Surface;
        grid.ColumnHeadersDefaultCellStyle.Font = _fontHeader;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grid.ColumnHeadersHeight = 34;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        grid.DefaultCellStyle.BackColor = Theme.Background;
        grid.DefaultCellStyle.ForeColor = Color.FromArgb(228, 228, 231);
        grid.DefaultCellStyle.SelectionBackColor = Theme.SurfaceHigh;
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.DefaultCellStyle.Font = _fontRegular;
        grid.DefaultCellStyle.Padding = new Padding(6, 2, 6, 2);
        grid.AlternatingRowsDefaultCellStyle.BackColor = Theme.Surface;
        grid.RowTemplate.Height = 34;

        var right = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleRight };

        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Select", HeaderText = "", Width = 36, Resizable = DataGridViewTriState.False });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RelScore", HeaderText = "Score", Width = 64, ReadOnly = true, DefaultCellStyle = right, ToolTipText = "Pontuação de compatibilidade com o vídeo" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Match", HeaderText = "Origem", Width = 104, ReadOnly = true, ToolTipText = "HASH = sincronia exata com o arquivo de vídeo · OpenSubtitles / SubDL = busca no site · LOCAL = pasta de legendas locais" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lang", HeaderText = "Idioma", Width = 64, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "Arquivo da legenda", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 55, MinimumWidth = 160 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Release", HeaderText = "Release", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 45, MinimumWidth = 120 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Downloads", HeaderText = "Downloads", Width = 86, ReadOnly = true, DefaultCellStyle = new DataGridViewCellStyle(right) { Format = "N0" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rating", HeaderText = "Nota", Width = 56, ReadOnly = true, DefaultCellStyle = new DataGridViewCellStyle(right) { Format = "0.0" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Fps", HeaderText = "FPS", Width = 64, ReadOnly = true, DefaultCellStyle = new DataGridViewCellStyle(right) { Format = "0.###" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Flags", HeaderText = "Avisos", Width = 90, ReadOnly = true, ToolTipText = "IA = tradução automática · HI = para deficientes auditivos · Parcial = só partes estrangeiras" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", Visible = false });

        grid.CurrentCellDirtyStateChanged += (s, e) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)
            {
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };
        grid.CellValueChanged += DgvSubtitles_CellValueChanged;
        // Clicking anywhere on a row toggles its checkbox
        grid.CellClick += (s, e) =>
        {
            if (e.RowIndex < 0 || grid.Columns[e.ColumnIndex].Name == "Select") return;
            var cell = grid.Rows[e.RowIndex].Cells["Select"];
            cell.Value = !(cell.Value is true);
        };

        return grid;
    }

    private Button CreateButton(string text, int width, Color backColor, Color foreColor, Color hoverColor)
    {
        var btn = new Button
        {
            Text = text,
            Size = new Size(width, 32),
            Anchor = AnchorStyles.None,
            Margin = new Padding(6, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = foreColor,
            Font = _fontBold,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.MouseOverBackColor = hoverColor;
        btn.FlatAppearance.MouseDownBackColor = hoverColor;
        btn.EnabledChanged += (s, e) =>
        {
            btn.BackColor = btn.Enabled ? backColor : Theme.Surface;
            btn.ForeColor = btn.Enabled ? foreColor : Theme.Border;
        };
        return btn;
    }

    private static Label CreateLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        ForeColor = Theme.TextMuted,
        Margin = new Padding(6, 0, 0, 0)
    };

    private Label CreateHeader(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Top,
        Height = 34,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(12, 0, 12, 0),
        BackColor = Theme.Surface,
        ForeColor = Theme.TextMuted,
        Font = _fontHeader,
        AutoEllipsis = true
    };

    #endregion

    #region Video list

    private static (string Text, Color Color) DescribeStatus(FileItem item, string lang) => item.Status switch
    {
        FileStatus.Pending => ("Aguardando busca", Theme.TextMuted),
        FileStatus.Searching => ("Buscando…", Theme.AccentText),
        FileStatus.Found when !string.IsNullOrEmpty(item.ResultLanguage) && !item.ResultLanguage.Equals(lang, StringComparison.OrdinalIgnoreCase)
            => ($"{item.Count} legenda(s) em {item.ResultLanguage}", Theme.Warning),
        FileStatus.Found => ($"{item.Count} legenda(s) encontrada(s)", Theme.Success),
        FileStatus.NotFound => ("Nenhuma legenda encontrada", Theme.Danger),
        FileStatus.NoSubMarker => ("Sem legenda (.nosub) · clique duplo para tentar de novo", Theme.Warning),
        FileStatus.Exists => ("Legenda já existe", Theme.TextMuted),
        FileStatus.Downloaded => ("Legenda baixada", Theme.Success),
        FileStatus.Error => ("Erro na API · clique duplo para tentar de novo", Theme.Danger),
        _ => (string.Empty, Theme.TextMuted)
    };

    private void LstFiles_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= lstFiles.Items.Count) return;
        if (lstFiles.Items[e.Index] is not FileItem item) return;

        bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var g = e.Graphics;
        var bounds = e.Bounds;

        using (var bg = new SolidBrush(isSelected ? Theme.SurfaceHigh : Theme.Background))
        {
            g.FillRectangle(bg, bounds);
        }

        if (isSelected)
        {
            using var accent = new SolidBrush(Theme.Accent);
            g.FillRectangle(accent, bounds.Left, bounds.Top, 3, bounds.Height);
        }

        var (statusText, statusColor) = DescribeStatus(item, cmbLanguage.Text);

        // Status dot
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(statusColor))
        {
            g.FillEllipse(dot, bounds.Left + 14, bounds.Top + (bounds.Height - 8) / 2, 8, 8);
        }
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;

        int textLeft = bounds.Left + 32;
        int textWidth = bounds.Width - textLeft - 10;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        var nameRect = new Rectangle(textLeft, bounds.Top + 5, textWidth, 20);
        TextRenderer.DrawText(g, item.FileName, isSelected ? _fontBold : _fontRegular, nameRect, Theme.Text, flags);

        var statusRect = new Rectangle(textLeft, bounds.Top + 25, textWidth, 18);
        var statusSize = TextRenderer.MeasureText(g, statusText, _fontSmall, statusRect.Size, flags);
        TextRenderer.DrawText(g, statusText, _fontSmall, statusRect, statusColor, flags);

        if (!string.IsNullOrEmpty(item.Folder) && statusSize.Width + 20 < textWidth)
        {
            var folderRect = new Rectangle(textLeft + statusSize.Width, statusRect.Top, textWidth - statusSize.Width, statusRect.Height);
            TextRenderer.DrawText(g, "  ·  " + item.Folder, _fontSmall, folderRect, Theme.TextDim, flags);
        }

        using var pen = new Pen(Theme.SurfaceHigh, 1);
        g.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
    }

    private void LstFiles_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right) return;
        int index = lstFiles.IndexFromPoint(e.Location);
        if (index >= 0) lstFiles.SelectedIndex = index;
    }

    private void LstFiles_DoubleClick(object? sender, EventArgs e)
    {
        if (lstFiles.SelectedItem is FileItem item &&
            item.Status is FileStatus.NoSubMarker or FileStatus.NotFound or FileStatus.Error or FileStatus.Pending)
        {
            RetrySelected();
        }
    }

    private void RefreshItem(FileItem item)
    {
        int index = lstFiles.Items.IndexOf(item);
        if (index >= 0)
        {
            lstFiles.Invalidate(lstFiles.GetItemRectangle(index));
        }

        if (ReferenceEquals(lstFiles.SelectedItem, item))
        {
            UpdateSubtitlesPane();
        }

        UpdateSummary();
    }

    private IEnumerable<FileItem> AllItems => lstFiles.Items.OfType<FileItem>();

    private void UpdateSummary()
    {
        var items = AllItems.ToList();
        if (items.Count == 0)
        {
            lblFilesHeader.Text = "VÍDEOS";
        }
        else
        {
            int found = items.Count(i => i.Status == FileStatus.Found);
            int done = items.Count(i => i.Status is FileStatus.Exists or FileStatus.Downloaded);
            int missing = items.Count(i => i.Status is FileStatus.NotFound or FileStatus.NoSubMarker or FileStatus.Error);
            lblFilesHeader.Text = $"VÍDEOS ({items.Count})   ·   {found} encontrados   ·   {done} prontos   ·   {missing} sem legenda";
        }

        int subCount = _selectedSubtitlesPerFile.Values.Sum(s => s.Count);
        int videoCount = _selectedSubtitlesPerFile.Count(kvp => kvp.Value.Count > 0);
        lblSelection.Text = subCount == 0
            ? "Nenhuma legenda selecionada"
            : $"{subCount} legenda(s) selecionada(s) em {videoCount} vídeo(s)";
        btnDownload.Enabled = !_busy && subCount > 0;
    }

    #endregion

    #region Subtitles grid

    private void UpdateSubtitlesPane()
    {
        _populatingGrid = true;
        dgvSubtitles.Rows.Clear();

        var item = lstFiles.SelectedItem as FileItem;
        string lang = cmbLanguage.Text;
        lblSubtitlesHeader.Text = item == null ? "LEGENDAS" : $"LEGENDAS  ·  {item.FileName}";

        if (item != null && _searchResults.TryGetValue(item.Path, out var subs) && subs.Any())
        {
            var selectedSet = _selectedSubtitlesPerFile.TryGetValue(item.Path, out var set) ? set : new HashSet<int>();

            foreach (var sub in subs.Where(s => s.Attributes.Files.Any()))
            {
                var attrs = sub.Attributes;
                var file = attrs.Files.First();

                string origin = attrs.MoviehashMatch ? "HASH"
                    : !string.IsNullOrEmpty(sub.LocalFilePath) ? "LOCAL"
                    : sub.Provider == SubDlService.ProviderName ? "SubDL"
                    : "OpenSubtitles";
                var flags = new List<string>();
                if (attrs.MachineTranslated || attrs.AiTranslated) flags.Add("IA");
                if (attrs.HearingImpaired) flags.Add("HI");
                if (attrs.ForeignPartsOnly) flags.Add("Parcial");

                int rowIndex = dgvSubtitles.Rows.Add(
                    selectedSet.Contains(file.FileId),
                    attrs.ReleaseMatchScore,
                    origin,
                    attrs.Language,
                    file.FileName,
                    attrs.Release,
                    attrs.DownloadCount,
                    attrs.Ratings,
                    attrs.Fps,
                    string.Join(" · ", flags),
                    file.FileId);

                var row = dgvSubtitles.Rows[rowIndex];
                row.Cells["FileName"].ToolTipText = file.FileName;
                row.Cells["Release"].ToolTipText = attrs.Release;

                if (attrs.MoviehashMatch)
                {
                    row.Cells["Match"].Style.ForeColor = Theme.Success;
                    row.Cells["Match"].Style.Font = _fontBold;
                }
                else if (origin == "LOCAL")
                {
                    row.Cells["Match"].Style.ForeColor = Theme.AccentText;
                }

                if (flags.Any())
                {
                    row.Cells["Flags"].Style.ForeColor = Theme.Warning;
                }

                if (!attrs.Language.Equals(lang, StringComparison.OrdinalIgnoreCase))
                {
                    row.Cells["Lang"].Style.ForeColor = Theme.Warning;
                }

                row.Cells["RelScore"].Style.ForeColor = attrs.ReleaseMatchScore > 0 ? Theme.Success
                    : attrs.ReleaseMatchScore < 0 ? Theme.Danger
                    : Theme.TextMuted;
            }

            dgvSubtitles.ClearSelection();
            dgvSubtitles.Visible = true;
            lblEmptyState.Visible = false;
        }
        else
        {
            dgvSubtitles.Visible = false;
            lblEmptyState.Visible = true;
            lblEmptyState.Text = EmptyStateText(item, lang, lstFiles.Items.Count > 0);
        }

        bool hasRows = dgvSubtitles.Rows.Count > 0;
        btnSelectAll.Enabled = hasRows && !_busy;
        btnSelectNone.Enabled = hasRows && !_busy;
        _populatingGrid = false;
    }

    private static string EmptyStateText(FileItem? item, string lang, bool hasItems)
    {
        if (item == null && hasItems)
        {
            return "Selecione um vídeo à esquerda para ver as legendas encontradas.";
        }

        if (item == null)
        {
            return "Escolha uma pasta e clique em \"Buscar legendas\".\nDepois selecione um vídeo à esquerda para ver as legendas encontradas.";
        }

        return item.Status switch
        {
            FileStatus.Pending => "Este vídeo ainda não foi pesquisado.\nClique duas vezes nele para buscar agora.",
            FileStatus.Searching => "Buscando legendas…",
            FileStatus.Exists => $"Este vídeo já tem uma legenda ({Path.GetFileName(SubtitleDownloaderService.GetSubtitlePath(item.Path, lang))}).\nUse \"Buscar novamente\" no menu do botão direito para procurar outras.",
            FileStatus.Downloaded => "Legenda baixada com sucesso.",
            FileStatus.NoSubMarker => "Uma busca anterior não encontrou legendas (arquivo .nosub).\nClique duas vezes no vídeo ou use \"Limpar .nosub\" para tentar de novo.",
            FileStatus.Error => "A API do OpenSubtitles ou do SubDL retornou um erro.\nClique duas vezes no vídeo para tentar de novo.",
            _ => "Nenhuma legenda encontrada para este vídeo."
        };
    }

    private void DgvSubtitles_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_populatingGrid || e.RowIndex < 0 || dgvSubtitles.Columns[e.ColumnIndex].Name != "Select") return;
        if (lstFiles.SelectedItem is not FileItem item) return;

        bool isChecked = dgvSubtitles.Rows[e.RowIndex].Cells["Select"].Value is true;
        int fileId = (int)dgvSubtitles.Rows[e.RowIndex].Cells["Id"].Value;

        if (!_selectedSubtitlesPerFile.TryGetValue(item.Path, out var set))
        {
            set = new HashSet<int>();
            _selectedSubtitlesPerFile[item.Path] = set;
        }

        if (isChecked) set.Add(fileId);
        else set.Remove(fileId);

        UpdateSummary();
    }

    private void SetAllChecks(bool value)
    {
        if (lstFiles.SelectedItem is not FileItem) return;
        dgvSubtitles.EndEdit();
        foreach (DataGridViewRow row in dgvSubtitles.Rows)
        {
            row.Cells["Select"].Value = value;
        }
    }

    #endregion

    #region Search

    private void BtnBrowse_Click(object? sender, EventArgs e)
    {
        using var fbd = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Escolha a pasta com os vídeos" };
        if (Directory.Exists(txtPath.Text)) fbd.InitialDirectory = txtPath.Text;

        if (fbd.ShowDialog(this) == DialogResult.OK)
        {
            txtPath.Text = fbd.SelectedPath;
        }
    }

    private void Form_DragEnter(object? sender, DragEventArgs e)
    {
        if (!_busy && e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            e.Effect = DragDropEffects.Copy;
        }
    }

    private void Form_DragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

        string path = paths[0];
        txtPath.Text = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path;
        BtnScan_Click(sender, e);
    }

    private void CmbHearingImpaired_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (cmbHearingImpaired.SelectedIndex >= 0)
        {
            _downloader.HearingImpairedPreference = (HearingImpairedPreference)cmbHearingImpaired.SelectedIndex;
        }
    }

    private void CmbLanguage_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_busy || !AllItems.Any()) return;

        // Results and markers are per language: previous results no longer apply
        foreach (var item in AllItems)
        {
            item.Status = FileStatus.Pending;
        }
        _searchResults.Clear();
        _selectedSubtitlesPerFile.Clear();
        lstFiles.Invalidate();
        UpdateSubtitlesPane();
        UpdateSummary();
        lblStatus.Text = $"Idioma alterado para {cmbLanguage.Text}. Clique em \"Buscar legendas\" para pesquisar de novo.";
    }

    private async void BtnScan_Click(object? sender, EventArgs e)
    {
        if (_searchCts != null)
        {
            _searchCts.Cancel();
            btnScan.Enabled = false;
            lblStatus.Text = "Cancelando…";
            return;
        }

        if (_busy) return;

        string path = txtPath.Text.Trim();
        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, "Selecione uma pasta válida.", "Pasta inválida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        List<string> files;
        int skippedExtras;
        try
        {
            files = MediaLibrary.FindVideos(path, out skippedExtras);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error listing video files in {Path}", path);
            MessageBox.Show(this, $"Não foi possível ler a pasta:\n{ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _searchResults.Clear();
        _selectedSubtitlesPerFile.Clear();
        lstFiles.BeginUpdate();
        lstFiles.Items.Clear();
        foreach (var file in files)
        {
            string relativeFolder = Path.GetRelativePath(path, Path.GetDirectoryName(file) ?? path);
            lstFiles.Items.Add(new FileItem { Path = file, Folder = relativeFolder == "." ? string.Empty : relativeFolder });
        }
        lstFiles.EndUpdate();
        UpdateSubtitlesPane();
        UpdateSummary();

        if (!files.Any())
        {
            lblStatus.Text = "Nenhum vídeo encontrado.";
            MessageBox.Show(this, "Nenhum arquivo de vídeo encontrado nesta pasta.", "Nada encontrado", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        await RunSearchBatchAsync(AllItems.ToList(), force: false);

        if (skippedExtras > 0)
        {
            lblStatus.Text += $" {skippedExtras} extra(s) ignorado(s) (Featurettes, Deleted Scenes, Trailers…).";
        }
    }

    /// <summary>
    /// Searches the given videos one by one. With force=false, videos that already have a subtitle or a .nosub marker are skipped.
    /// </summary>
    private async Task RunSearchBatchAsync(List<FileItem> items, bool force)
    {
        if (!items.Any()) return;

        string lang = cmbLanguage.Text;
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;
        SetBusy(true, cancellable: true);
        progressBar.Maximum = items.Count;
        progressBar.Value = 0;

        int processed = 0;
        try
        {
            foreach (var item in items)
            {
                if (token.IsCancellationRequested) break;

                lblStatus.Text = $"Buscando {processed + 1}/{items.Count}: {item.FileName}";
                await SearchItemAsync(item, lang, force);
                processed++;
                progressBar.Value = processed;
            }
        }
        finally
        {
            _searchCts.Dispose();
            _searchCts = null;
            SetBusy(false);
        }

        var all = AllItems.ToList();
        lblStatus.Text = processed < items.Count
            ? $"Busca cancelada ({processed}/{items.Count} vídeos processados)."
            : $"Busca concluída: {all.Count(i => i.Status == FileStatus.Found)} com resultados, " +
              $"{all.Count(i => i.Status is FileStatus.NotFound or FileStatus.NoSubMarker)} sem legenda, " +
              $"{all.Count(i => i.Status == FileStatus.Error)} com erro.";
    }

    private async Task SearchItemAsync(FileItem item, string lang, bool force)
    {
        _searchResults.Remove(item.Path);
        _selectedSubtitlesPerFile.Remove(item.Path);

        if (!force && File.Exists(SubtitleDownloaderService.GetSubtitlePath(item.Path, lang)))
        {
            item.Status = FileStatus.Exists;
            RefreshItem(item);
            return;
        }

        if (!force && SubtitleDownloaderService.HasNoSubMarker(item.Path, lang))
        {
            item.Status = FileStatus.NoSubMarker;
            RefreshItem(item);
            return;
        }

        item.Status = FileStatus.Searching;
        RefreshItem(item);

        try
        {
            var (subs, apiError) = await _downloader.SearchSubtitlesAsync(item.Path, lang);
            _searchResults[item.Path] = subs;
            AutoSelectBest(item.Path, subs);

            if (subs.Any())
            {
                item.Status = FileStatus.Found;
                item.Count = subs.Count;
                item.ResultLanguage = subs.First().Attributes.Language;
            }
            else if (apiError)
            {
                item.Status = FileStatus.Error;
            }
            else
            {
                item.Status = FileStatus.NotFound;
                _downloader.MarkNoSubtitles(item.Path, lang);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error searching subtitles for {File}", item.Path);
            item.Status = FileStatus.Error;
        }

        RefreshItem(item);
    }

    /// <summary>Pre-selects hash matches or, failing that, the best-scored subtitle.</summary>
    private void AutoSelectBest(string filePath, List<SubtitleData> subs)
    {
        var selected = new HashSet<int>();

        foreach (var sub in subs.Where(s => s.Attributes.MoviehashMatch && s.Attributes.Files.Any()))
        {
            selected.Add(sub.Attributes.Files.First().FileId);
        }

        if (!selected.Any() && subs.Any())
        {
            var best = subs.First();
            if (best.Attributes.ReleaseMatchScore > 0 && !best.Attributes.ForeignPartsOnly && best.Attributes.Files.Any())
            {
                selected.Add(best.Attributes.Files.First().FileId);
            }
        }

        if (selected.Any())
        {
            _selectedSubtitlesPerFile[filePath] = selected;
        }
    }

    private async void RetrySelected()
    {
        if (_busy || lstFiles.SelectedItem is not FileItem item) return;

        try
        {
            _downloader.ClearNoSubMarker(item.Path, cmbLanguage.Text);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete .nosub marker for {File}", item.Path);
        }

        await RunSearchBatchAsync(new List<FileItem> { item }, force: true);
    }

    private void OpenSelectedFolder()
    {
        if (lstFiles.SelectedItem is not FileItem item) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open Explorer for {File}", item.Path);
        }
    }

    private void SetBusy(bool busy, bool cancellable = false)
    {
        _busy = busy;
        txtPath.Enabled = !busy;
        btnBrowse.Enabled = !busy;
        cmbLanguage.Enabled = !busy;
        btnClearNoSub.Enabled = !busy;
        btnClearSubs.Enabled = !busy;
        btnScan.Enabled = !busy || cancellable;
        btnScan.Text = busy && cancellable ? "Cancelar" : "Buscar legendas";
        progressBar.Visible = busy;

        bool hasRows = dgvSubtitles.Rows.Count > 0;
        btnSelectAll.Enabled = !busy && hasRows;
        btnSelectNone.Enabled = !busy && hasRows;
        UpdateSummary();
    }

    #endregion

    #region Download

    private async void BtnDownload_Click(object? sender, EventArgs e)
    {
        if (_busy) return;

        var work = _selectedSubtitlesPerFile.Where(kvp => kvp.Value.Any()).ToList();
        if (!work.Any())
        {
            MessageBox.Show(this, "Selecione pelo menos uma legenda para baixar.", "Nada selecionado", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string lang = cmbLanguage.Text;
        int ok = 0;
        var failed = new List<string>();

        SetBusy(true);
        progressBar.Maximum = work.Count;
        progressBar.Value = 0;

        try
        {
            foreach (var (filePath, selectedIds) in work)
            {
                if (!_searchResults.TryGetValue(filePath, out var allSubsForFile)) continue;

                var subsToDownload = allSubsForFile
                    .Where(s => s.Attributes.Files.Any(f => selectedIds.Contains(f.FileId)))
                    .ToList();

                lblStatus.Text = $"Baixando {progressBar.Value + 1}/{work.Count}: {Path.GetFileName(filePath)}";

                bool success = false;
                try
                {
                    success = subsToDownload.Any() && await _downloader.DownloadSubtitlesAsync(filePath, lang, subsToDownload);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error downloading subtitles for {File}", filePath);
                }

                var item = AllItems.FirstOrDefault(i => i.Path == filePath);
                if (success)
                {
                    ok++;
                    _selectedSubtitlesPerFile.Remove(filePath);
                    if (item != null)
                    {
                        item.Status = FileStatus.Downloaded;
                        RefreshItem(item);
                    }
                }
                else
                {
                    failed.Add(Path.GetFileName(filePath));
                }

                progressBar.Value++;
            }
        }
        finally
        {
            SetBusy(false);
            UpdateSubtitlesPane();
        }

        lblStatus.Text = failed.Any()
            ? $"Download concluído: {ok} vídeo(s) com sucesso, {failed.Count} com falha."
            : $"Download concluído: legendas salvas para {ok} vídeo(s).";

        if (failed.Any())
        {
            string list = string.Join("\n", failed.Take(10).Select(f => "• " + f)) + (failed.Count > 10 ? $"\n… e mais {failed.Count - 10}" : "");
            MessageBox.Show(this,
                $"{ok} vídeo(s) baixado(s) com sucesso.\n\nFalha em {failed.Count} vídeo(s):\n{list}\n\nVeja o log para detalhes (limite diário da API, por exemplo).",
                "Download concluído com falhas", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    #endregion

    #region Cleanup

    private async void BtnClearNoSub_Click(object? sender, EventArgs e)
    {
        if (_busy) return;

        string path = txtPath.Text.Trim();
        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, "Selecione uma pasta válida.", "Pasta inválida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string[] markers;
        try
        {
            markers = Directory.GetFiles(path, "*.nosub", SearchOption.AllDirectories);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error listing .nosub files in {Path}", path);
            MessageBox.Show(this, $"Não foi possível ler a pasta:\n{ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var retryItems = AllItems.Where(i => i.Status is FileStatus.NoSubMarker or FileStatus.NotFound).ToList();

        if (markers.Length == 0 && retryItems.Count == 0)
        {
            MessageBox.Show(this, "Nenhum arquivo .nosub encontrado nesta pasta.", "Nada para limpar", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string question =
            $"Foram encontrados {markers.Length} marcador(es) .nosub nesta pasta e subpastas.\n\n" +
            "Eles são criados quando nenhuma legenda é encontrada e fazem as próximas buscas pularem esses vídeos.\n\n" +
            (retryItems.Any()
                ? $"Remover os marcadores e buscar novamente {retryItems.Count} vídeo(s) agora?"
                : "Remover os marcadores para que esses vídeos sejam buscados de novo?");

        if (MessageBox.Show(this, question, "Limpar .nosub", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        int deleted = 0;
        int failures = 0;
        foreach (var marker in markers)
        {
            try
            {
                File.Delete(marker);
                deleted++;
                _logger.LogInformation("Deleted nosub marker file: {File}", marker);
            }
            catch (Exception ex)
            {
                failures++;
                _logger.LogWarning(ex, "Could not delete nosub marker {File}", marker);
            }
        }

        lblStatus.Text = failures > 0
            ? $"{deleted} marcador(es) .nosub removido(s), {failures} não puderam ser apagados."
            : $"{deleted} marcador(es) .nosub removido(s).";

        if (retryItems.Any())
        {
            await RunSearchBatchAsync(retryItems, force: false);
        }
    }

    private void BtnClearSubs_Click(object? sender, EventArgs e)
    {
        if (_busy) return;

        string path = txtPath.Text.Trim();
        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, "Selecione uma pasta válida.", "Pasta inválida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            var srtFiles = Directory.GetFiles(path, "*.srt", SearchOption.AllDirectories);
            var nosubFiles = Directory.GetFiles(path, "*.nosub", SearchOption.AllDirectories);

            if (srtFiles.Length == 0 && nosubFiles.Length == 0)
            {
                MessageBox.Show(this, "Nenhuma legenda (.srt) ou marcador (.nosub) encontrado nesta pasta.", "Nada para apagar", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var result = MessageBox.Show(this,
                $"Apagar permanentemente {srtFiles.Length} legenda(s) .srt e {nosubFiles.Length} marcador(es) .nosub desta pasta e de todas as subpastas?\n\n" +
                "Isso inclui legendas que você não baixou por este programa. Esta ação não pode ser desfeita.",
                "Apagar legendas",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (result != DialogResult.Yes) return;

            int srtCount = 0;
            int nosubCount = 0;
            foreach (var file in srtFiles)
            {
                File.Delete(file);
                srtCount++;
                _logger.LogInformation("Deleted subtitle file: {File}", file);
            }
            foreach (var file in nosubFiles)
            {
                File.Delete(file);
                nosubCount++;
                _logger.LogInformation("Deleted nosub marker file: {File}", file);
            }

            lblStatus.Text = $"Apagadas {srtCount} legenda(s) e {nosubCount} marcador(es) .nosub.";

            // Existing items are now out of date: mark them as not searched yet
            foreach (var item in AllItems)
            {
                item.Status = FileStatus.Pending;
            }
            _searchResults.Clear();
            _selectedSubtitlesPerFile.Clear();
            lstFiles.Invalidate();
            UpdateSubtitlesPane();
            UpdateSummary();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error clearing subtitles in directory {Path}", path);
            MessageBox.Show(this, $"Ocorreu um erro ao apagar os arquivos:\n{ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    #endregion

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Dark title bar (Windows 10 20H1+ / Windows 11); ignored on older versions
        int enabled = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _searchCts?.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fontRegular.Dispose();
            _fontBold.Dispose();
            _fontSmall.Dispose();
            _fontHeader.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown)
            {
                base.OnRenderToolStripBorder(e);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Border;
            base.OnRenderItemText(e);
        }

        private sealed class DarkColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Theme.Surface;
            public override Color MenuBorder => Theme.Border;
            public override Color MenuItemBorder => Theme.SurfaceHigh;
            public override Color MenuItemSelected => Theme.SurfaceHigh;
            public override Color ImageMarginGradientBegin => Theme.Surface;
            public override Color ImageMarginGradientMiddle => Theme.Surface;
            public override Color ImageMarginGradientEnd => Theme.Surface;
            public override Color StatusStripGradientBegin => Theme.Surface;
            public override Color StatusStripGradientEnd => Theme.Surface;
        }
    }
}
