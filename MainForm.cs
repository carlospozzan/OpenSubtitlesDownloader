using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Models;
using OpenSubtitlesDownloader.Services;

namespace OpenSubtitlesDownloader;

public partial class MainForm : Form
{
    private readonly SubtitleDownloaderService _downloader;
    private readonly ILogger<MainForm> _logger;
    private readonly IConfiguration _config;
    private readonly Dictionary<string, List<SubtitleData>> _searchResults = new();
    
    // Store selected FileIds per video file path
    private readonly Dictionary<string, HashSet<int>> _selectedSubtitlesPerFile = new();

    private TextBox txtPath;
    private Button btnBrowse;
    private Button btnScan;
    private ComboBox cmbLanguage;
    private ListBox lstFiles;
    private DataGridView dgvSubtitles;
    private Button btnDownload;
    private Button btnSelectAll;
    private Button btnClearSubs;
    private StatusStrip statusStrip;
    private ToolStripStatusLabel lblStatus;
    private SplitContainer splitContainer;
    private Panel topPanel;
    private Panel bottomPanel;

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
    }

    private void InitializeComponent()
    {
        this.Text = "OpenSubtitles Downloader";
        this.Size = new Size(1200, 720);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = Color.FromArgb(24, 24, 26);

        topPanel = new Panel { Dock = DockStyle.Top, Height = 60, Padding = new Padding(15, 15, 15, 15), BackColor = Color.FromArgb(24, 24, 26) };
        bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(15, 12, 15, 12), BackColor = Color.FromArgb(24, 24, 26) };
        
        txtPath = new TextBox 
        { 
            Width = 500, 
            Location = new Point(15, 18), 
            BackColor = Color.FromArgb(39, 39, 42), 
            ForeColor = Color.FromArgb(244, 244, 245), 
            BorderStyle = BorderStyle.FixedSingle, 
            Font = new Font("Segoe UI", 10f) 
        };
        
        btnBrowse = new Button { Text = "Browse...", Location = new Point(525, 16), Size = new Size(80, 26) };
        StyleButton(btnBrowse, Color.FromArgb(63, 63, 70), Color.FromArgb(244, 244, 245), Color.FromArgb(82, 82, 91));
        btnBrowse.Click += BtnBrowse_Click;

        cmbLanguage = new ComboBox 
        { 
            Location = new Point(615, 17), 
            Width = 80, 
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(39, 39, 42), 
            ForeColor = Color.FromArgb(244, 244, 245), 
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f)
        };
        cmbLanguage.Items.AddRange(new[] { "pt-BR", "en", "es", "fr" });
        cmbLanguage.SelectedIndex = 0;

        btnScan = new Button { Text = "Scan & Search All", Location = new Point(705, 16), Size = new Size(150, 26) };
        StyleButton(btnScan, Color.FromArgb(79, 70, 229), Color.White, Color.FromArgb(99, 102, 241));
        btnScan.Click += BtnScan_Click;

        btnClearSubs = new Button { Text = "Clean Subtitles", Location = new Point(865, 16), Size = new Size(120, 26) };
        StyleButton(btnClearSubs, Color.FromArgb(220, 38, 38), Color.White, Color.FromArgb(239, 68, 68));
        btnClearSubs.Click += BtnClearSubs_Click;

        topPanel.Controls.Add(txtPath);
        topPanel.Controls.Add(btnBrowse);
        topPanel.Controls.Add(cmbLanguage);
        topPanel.Controls.Add(btnScan);
        topPanel.Controls.Add(btnClearSubs);

        btnDownload = new Button { Text = "Download All Selected", Dock = DockStyle.Right, Width = 180 };
        StyleButton(btnDownload, Color.FromArgb(79, 70, 229), Color.White, Color.FromArgb(99, 102, 241));
        btnDownload.Click += BtnDownload_Click;
        
        btnSelectAll = new Button { Text = "Select All (Current File)", Dock = DockStyle.Left, Width = 180 };
        StyleButton(btnSelectAll, Color.FromArgb(63, 63, 70), Color.FromArgb(244, 244, 245), Color.FromArgb(82, 82, 91));
        btnSelectAll.Click += BtnSelectAll_Click;

        bottomPanel.Controls.Add(btnSelectAll);
        bottomPanel.Controls.Add(btnDownload);

        statusStrip = new StatusStrip
        {
            BackColor = Color.FromArgb(24, 24, 26),
            ForeColor = Color.FromArgb(161, 161, 170),
            Font = new Font("Segoe UI", 9f),
            SizingGrip = false
        };
        lblStatus = new ToolStripStatusLabel { Text = "Ready", ForeColor = Color.FromArgb(161, 161, 170) };
        statusStrip.Items.Add(lblStatus);
        
        splitContainer = new SplitContainer 
        { 
            Dock = DockStyle.Fill, 
            SplitterDistance = 360, 
            SplitterWidth = 2,
            BackColor = Color.FromArgb(39, 39, 42)
        };
        splitContainer.Panel1.BackColor = Color.FromArgb(24, 24, 26);
        splitContainer.Panel2.BackColor = Color.FromArgb(24, 24, 26);
        
        lstFiles = new ListBox 
        { 
            Dock = DockStyle.Fill, 
            IntegralHeight = false,
            BackColor = Color.FromArgb(24, 24, 26),
            ForeColor = Color.FromArgb(244, 244, 245),
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9.5f),
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 32
        };
        lstFiles.SelectedIndexChanged += LstFiles_SelectedIndexChanged;
        lstFiles.DrawItem += LstFiles_DrawItem;
        splitContainer.Panel1.Controls.Add(lstFiles);

        dgvSubtitles = new DataGridView 
        { 
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoGenerateColumns = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false,
            BackgroundColor = Color.FromArgb(24, 24, 26),
            GridColor = Color.FromArgb(39, 39, 42),
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            EnableHeadersVisualStyles = false
        };

        dgvSubtitles.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(32, 32, 36);
        dgvSubtitles.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(161, 161, 170);
        dgvSubtitles.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(32, 32, 36);
        dgvSubtitles.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        dgvSubtitles.ColumnHeadersHeight = 36;
        dgvSubtitles.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        dgvSubtitles.DefaultCellStyle.BackColor = Color.FromArgb(24, 24, 26);
        dgvSubtitles.DefaultCellStyle.ForeColor = Color.FromArgb(228, 228, 231);
        dgvSubtitles.DefaultCellStyle.SelectionBackColor = Color.FromArgb(39, 39, 42);
        dgvSubtitles.DefaultCellStyle.SelectionForeColor = Color.White;
        dgvSubtitles.DefaultCellStyle.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        dgvSubtitles.DefaultCellStyle.Padding = new Padding(6, 4, 6, 4);

        dgvSubtitles.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(32, 32, 36);
        dgvSubtitles.AlternatingRowsDefaultCellStyle.ForeColor = Color.FromArgb(228, 228, 231);
        dgvSubtitles.AlternatingRowsDefaultCellStyle.SelectionBackColor = Color.FromArgb(39, 39, 42);
        dgvSubtitles.AlternatingRowsDefaultCellStyle.SelectionForeColor = Color.White;

        dgvSubtitles.RowTemplate.Height = 36;
        
        dgvSubtitles.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Select", HeaderText = "", Width = 40 });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "RelScore", HeaderText = "Tag Score", Width = 70, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lang", HeaderText = "Lang", Width = 55, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "Subtitle File Name", Width = 230, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Release", HeaderText = "Release Name", Width = 170, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Downloads", HeaderText = "DLs", Width = 60, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rating", HeaderText = "Rating", Width = 60, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Fps", HeaderText = "FPS", Width = 60, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Format", HeaderText = "Format", Width = 60, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Machine", HeaderText = "AI", Width = 40, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewCheckBoxColumn { Name = "HashMatch", HeaderText = "Hash Match", Width = 80, ReadOnly = true });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", Visible = false });
        dgvSubtitles.Columns.Add(new DataGridViewTextBoxColumn { Name = "Obj", Visible = false });

        dgvSubtitles.CurrentCellDirtyStateChanged += DgvSubtitles_CurrentCellDirtyStateChanged;
        dgvSubtitles.CellValueChanged += DgvSubtitles_CellValueChanged;

        splitContainer.Panel2.Controls.Add(dgvSubtitles);

        this.Controls.Add(splitContainer);
        this.Controls.Add(topPanel);
        this.Controls.Add(bottomPanel);
        this.Controls.Add(statusStrip);
    }

    private void StyleButton(Button btn, Color backColor, Color foreColor, Color hoverColor)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.FlatAppearance.BorderSize = 0;
        btn.BackColor = backColor;
        btn.ForeColor = foreColor;
        btn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        btn.Cursor = Cursors.Hand;
        
        btn.MouseEnter += (s, e) => btn.BackColor = hoverColor;
        btn.MouseLeave += (s, e) => btn.BackColor = backColor;
    }

    private void LstFiles_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        
        bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        
        Color backColor = isSelected ? Color.FromArgb(79, 70, 229) : Color.FromArgb(24, 24, 26);
        Color textColor = isSelected ? Color.White : Color.FromArgb(244, 244, 245);
        
        using (var brush = new SolidBrush(backColor))
        {
            e.Graphics.FillRectangle(brush, e.Bounds);
        }
        
        string text = lstFiles.Items[e.Index].ToString() ?? "";
        var textBounds = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 24, e.Bounds.Height);
        
        using (var font = new Font("Segoe UI", 9.5f, isSelected ? FontStyle.Bold : FontStyle.Regular))
        using (var brush = new SolidBrush(textColor))
        {
            var sf = new StringFormat
            {
                LineAlignment = StringAlignment.Center,
                Alignment = StringAlignment.Near
            };
            e.Graphics.DrawString(text, font, brush, textBounds, sf);
        }
        
        // Custom subtle border between items to look clean
        using (var pen = new Pen(Color.FromArgb(39, 39, 42), 1))
        {
            e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }
    }

    private void BtnBrowse_Click(object? sender, EventArgs e)
    {
        using var fbd = new FolderBrowserDialog();
        if (fbd.ShowDialog(this) == DialogResult.OK)
        {
            txtPath.Text = fbd.SelectedPath;
        }
    }

    private async void BtnScan_Click(object? sender, EventArgs e)
    {
        string path = txtPath.Text;
        if (!Directory.Exists(path))
        {
            MessageBox.Show("Please select a valid directory.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        string lang = cmbLanguage.Text;
        var extensions = new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv" };
        var files = Directory.GetFiles(path, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .ToList();

        if (!files.Any())
        {
            MessageBox.Show("No video files found.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        btnScan.Enabled = false;
        lstFiles.Items.Clear();
        dgvSubtitles.Rows.Clear();
        _searchResults.Clear();
        _selectedSubtitlesPerFile.Clear();

        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            lblStatus.Text = $"Searching {i + 1}/{files.Count}: {Path.GetFileName(file)}";
            
            string expectedSubtitlePath = Path.Combine(Path.GetDirectoryName(file) ?? "", Path.GetFileNameWithoutExtension(file) + $".{lang}.srt");
            if (File.Exists(expectedSubtitlePath))
            {
                lstFiles.Items.Add($"[EXISTS] {Path.GetFileName(file)}");
                continue;
            }

            var (subs, err) = await _downloader.SearchSubtitlesAsync(file, lang);
            _searchResults[file] = subs;
            
            // Auto-select hash matches
            bool hashSelected = false;
            foreach (var sub in subs)
            {
                if (sub.Attributes.MoviehashMatch && sub.Attributes.Files.Any())
                {
                    if (!_selectedSubtitlesPerFile.ContainsKey(file))
                    {
                        _selectedSubtitlesPerFile[file] = new HashSet<int>();
                    }
                    _selectedSubtitlesPerFile[file].Add(sub.Attributes.Files.First().FileId);
                    hashSelected = true;
                }
            }

            if (!hashSelected && subs.Any())
            {
                var bestSub = subs.First();
                if (bestSub.Attributes.ReleaseMatchScore > 0 && !bestSub.Attributes.ForeignPartsOnly && bestSub.Attributes.Files.Any())
                {
                    if (!_selectedSubtitlesPerFile.ContainsKey(file))
                    {
                        _selectedSubtitlesPerFile[file] = new HashSet<int>();
                    }
                    _selectedSubtitlesPerFile[file].Add(bestSub.Attributes.Files.First().FileId);
                }
            }
            
            string prefix;
            if (subs.Any())
            {
                string firstLang = subs.First().Attributes.Language;
                prefix = !string.IsNullOrEmpty(firstLang) && !firstLang.Equals(lang, StringComparison.OrdinalIgnoreCase) 
                    ? $"[{subs.Count} found ({firstLang})]" 
                    : $"[{subs.Count} found]";
            }
            else
            {
                prefix = "[NO SUBS]";
            }
            lstFiles.Items.Add(new FileItem { Path = file, DisplayName = $"{prefix} {Path.GetFileName(file)}" });
        }

        lblStatus.Text = "Scan complete.";
        btnScan.Enabled = true;
    }

    private void LstFiles_SelectedIndexChanged(object? sender, EventArgs e)
    {
        dgvSubtitles.Rows.Clear();
        if (lstFiles.SelectedItem is FileItem item && _searchResults.TryGetValue(item.Path, out var subs))
        {
            if (!_selectedSubtitlesPerFile.ContainsKey(item.Path))
            {
                _selectedSubtitlesPerFile[item.Path] = new HashSet<int>();
            }

            var selectedSet = _selectedSubtitlesPerFile[item.Path];

            foreach (var sub in subs)
            {
                if (sub.Attributes.Files.Any())
                {
                    var file = sub.Attributes.Files.First();
                    bool isSelected = selectedSet.Contains(file.FileId);
                    
                    dgvSubtitles.Rows.Add(
                        isSelected, 
                        sub.Attributes.ReleaseMatchScore,
                        sub.Attributes.Language,
                        file.FileName, 
                        sub.Attributes.Release,
                        sub.Attributes.DownloadCount,
                        sub.Attributes.Ratings,
                        sub.Attributes.Fps,
                        sub.Attributes.Format,
                        sub.Attributes.MachineTranslated || sub.Attributes.AiTranslated,
                        sub.Attributes.MoviehashMatch,
                        file.FileId, 
                        sub
                    );
                }
            }
        }
    }

    private void DgvSubtitles_CurrentCellDirtyStateChanged(object? sender, EventArgs e)
    {
        if (dgvSubtitles.IsCurrentCellDirty)
        {
            dgvSubtitles.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }
    }

    private void DgvSubtitles_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex >= 0 && dgvSubtitles.Columns[e.ColumnIndex].Name == "Select")
        {
            if (lstFiles.SelectedItem is FileItem item)
            {
                bool isChecked = (bool)(dgvSubtitles.Rows[e.RowIndex].Cells["Select"].Value ?? false);
                int fileId = (int)dgvSubtitles.Rows[e.RowIndex].Cells["Id"].Value;

                if (!_selectedSubtitlesPerFile.ContainsKey(item.Path))
                {
                    _selectedSubtitlesPerFile[item.Path] = new HashSet<int>();
                }

                if (isChecked)
                    _selectedSubtitlesPerFile[item.Path].Add(fileId);
                else
                    _selectedSubtitlesPerFile[item.Path].Remove(fileId);
            }
        }
    }

    private void BtnSelectAll_Click(object? sender, EventArgs e)
    {
        if (lstFiles.SelectedItem is not FileItem item) return;

        foreach (DataGridViewRow row in dgvSubtitles.Rows)
        {
            row.Cells["Select"].Value = true;
        }
    }

    private async void BtnDownload_Click(object? sender, EventArgs e)
    {
        if (!_selectedSubtitlesPerFile.Any(kvp => kvp.Value.Any()))
        {
            MessageBox.Show("Please select at least one subtitle to download across any of the files.", "Info");
            return;
        }

        btnDownload.Enabled = false;
        string lang = cmbLanguage.Text;
        bool anySuccess = false;

        foreach (var kvp in _selectedSubtitlesPerFile)
        {
            string filePath = kvp.Key;
            var selectedIds = kvp.Value;

            if (!selectedIds.Any()) continue;

            if (_searchResults.TryGetValue(filePath, out var allSubsForFile))
            {
                var subsToDownload = allSubsForFile
                    .Where(s => s.Attributes.Files.Any(f => selectedIds.Contains(f.FileId)))
                    .ToList();

                if (subsToDownload.Any())
                {
                    lblStatus.Text = $"Downloading for {Path.GetFileName(filePath)}...";
                    bool success = await _downloader.DownloadSubtitlesAsync(filePath, lang, subsToDownload);
                    if (success) anySuccess = true;
                }
            }
        }

        lblStatus.Text = anySuccess ? "All selected downloads complete!" : "Downloads failed.";
        btnDownload.Enabled = true;

        if (anySuccess)
        {
            MessageBox.Show("Subtitles downloaded successfully!", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void BtnClearSubs_Click(object? sender, EventArgs e)
    {
        string path = txtPath.Text;
        if (!Directory.Exists(path))
        {
            MessageBox.Show("Please select a valid directory.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var result = MessageBox.Show(
            "Deseja realmente apagar permanentemente todas as legendas (.srt) e arquivos de marcação (.nosub) nesta pasta e subpastas?",
            "Confirmar Limpeza",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        );

        if (result != DialogResult.Yes) return;

        try
        {
            int srtCount = 0;
            int nosubCount = 0;

            var allFiles = Directory.GetFiles(path, "*.*", SearchOption.AllDirectories);
            foreach (var file in allFiles)
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".srt")
                {
                    File.Delete(file);
                    srtCount++;
                    _logger.LogInformation("Deleted subtitle file: {File}", file);
                }
                else if (ext == ".nosub")
                {
                    File.Delete(file);
                    nosubCount++;
                    _logger.LogInformation("Deleted nosub marker file: {File}", file);
                }
            }

            lblStatus.Text = $"Cleaned {srtCount} subtitles and {nosubCount} .nosub files.";
            MessageBox.Show(
                $"Limpeza concluída!\n\nLegendas (.srt) apagadas: {srtCount}\nArquivos .nosub apagados: {nosubCount}",
                "Limpeza Concluída",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );

            // Clear UI state to avoid out-of-sync data
            lstFiles.Items.Clear();
            dgvSubtitles.Rows.Clear();
            _searchResults.Clear();
            _selectedSubtitlesPerFile.Clear();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error clearing subtitles in directory {Path}", path);
            MessageBox.Show($"Ocorreu um erro ao apagar os arquivos: {ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private class FileItem
    {
        public string Path { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public override string ToString() => DisplayName;
    }
}
