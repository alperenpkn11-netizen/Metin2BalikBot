using System;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using Point = System.Drawing.Point;
namespace Metin2BalikBot;

internal static class Program
{
    [STAThread]
  static void Main()
{
    ApplicationConfiguration.Initialize();

    using (var licenseForm = new LicenseForm())
    {
        if (licenseForm.ShowDialog() != DialogResult.OK)
            return;
    }

   Application.Run(new MainForm());
}
}

public sealed class MainForm : Form
{
    private readonly Label licenseLabel = new()
    {
        Text = "LİSANS KONTROL EDİLİYOR...",
        AutoSize = false,
        Width = 470,
        Height = 25,
        ForeColor = Color.LightGreen,
        Font = new Font("Segoe UI", 9, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleCenter
    };

    private readonly System.Windows.Forms.Timer licenseTimer = new()
    {
        Interval = 600000
    };

    private string savedLicenseCode = "";
    private bool licenseCheckRunning = false;
    private DateTimeOffset? licenseExpiresAt;
    private bool lifetimeLicense;
    private bool licenseBlocked = false;

private readonly System.Windows.Forms.Timer licenseDisplayTimer = new()
{
    Interval = 60000
};

    private readonly Button[] chooseBaitButtons = Enumerable.Range(0, 5)
    .Select(i => new Button
    {
        Text = i == 0 ? "Ana Yem Seç" : $"Yedek Yem {i} Seç",
        Width = 150,
        Height = 34
    }).ToArray();
    private readonly Label[] baitCoordinateLabels = Enumerable.Range(0, 5)
    .Select(i => new Label
    {
        Text = "Koordinat: Seçilmedi",
        AutoSize = true,
        ForeColor = Color.DimGray,
        Font = new Font("Segoe UI", 9)
    }).ToArray();
   private readonly Label[] baitStatusLabels = Enumerable.Range(0, 5)
    .Select(i => new Label
    {
        Text = "○ SEÇİLMEDİ",
        AutoSize = true,
        ForeColor = Color.Gray,
        Font = new Font("Segoe UI", 8, FontStyle.Bold)
    }).ToArray();
    private readonly Button start = new()
{
    Text = "▶  BAŞLAT",
    Width = 190,
    Height = 55,
    BackColor = Color.FromArgb(25, 160, 95),
    ForeColor = Color.White,
    FlatStyle = FlatStyle.Flat,
    Font = new Font("Segoe UI", 12, FontStyle.Bold),
    Cursor = Cursors.Hand
};

private readonly Button stop = new()
{
    Text = "■  DURDUR",
    Width = 190,
    Height = 55,
    BackColor = Color.FromArgb(190, 45, 55),
    ForeColor = Color.White,
    FlatStyle = FlatStyle.Flat,
    Font = new Font("Segoe UI", 12, FontStyle.Bold),
    Cursor = Cursors.Hand,
    Enabled = false
};
private void StyleActionButtons()
{
    start.FlatAppearance.BorderSize = 2;
    start.FlatAppearance.BorderColor = Color.LimeGreen;
    start.FlatAppearance.MouseOverBackColor = Color.FromArgb(35, 190, 115);

    stop.FlatAppearance.BorderSize = 2;
    stop.FlatAppearance.BorderColor = Color.Crimson;
    stop.FlatAppearance.MouseOverBackColor = Color.FromArgb(220, 65, 75);
}
    private readonly Label baitLabel = new() { Text = "Yem konumu: seçilmedi", AutoSize = true };
    private readonly Label status = new() { Text = "Hazır", AutoSize = true, ForeColor = Color.DarkBlue };
    private readonly Label baitCounterLabel = new()
{
    Text = "Aktif yem: Ana Yem | Kullanım: 0 / 200",
    AutoSize = true,
    ForeColor = Color.DarkGreen
};
    private readonly NumericUpDown timeout = new() { Minimum = 10, Maximum = 180, Value = 45, Width = 70 };
    private readonly NumericUpDown threshold = new() { Minimum = 10, Maximum = 98, Value = 20, Width = 70 };
    private readonly TextBox gameWindowTitle = new()
{
    Width = 400,
    Height = 32,
    Text = "",
    PlaceholderText = "Metin2 pencere adını buraya yaz"
};
    private readonly Point?[] baitPoints = new Point?[5];
    private readonly Mat?[] baitReferences = new Mat?[5];
    private readonly string settingsPath;
    private readonly int clientNo;
    private MainForm? secondClient;
    private readonly MainForm? primaryClient;
    private bool dualStarting;
    private void ShowPanel()
    {
        if(IsDisposed) return;
        if(!Visible) Show();
        if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
        Activate();
        BringToFront();
    }
    private MainForm? OpenSecond()
    {
        if(clientNo!=1 || licenseBlocked || IsDisposed) return null;
        if(secondClient==null || secondClient.IsDisposed)
        {
            secondClient=new MainForm(2,this);
            var area=Screen.FromControl(this).WorkingArea;
            secondClient.StartPosition=FormStartPosition.Manual;
            int x=Right+8;
            if(x+secondClient.Width>area.Right)
                x=Left-secondClient.Width-8;
            if(x<area.Left)
                x=Math.Min(area.Right-secondClient.Width,Left+80);
            secondClient.Location=new Point(Math.Max(area.Left,x),
                Math.Max(area.Top,Math.Min(Top+30,area.Bottom-secondClient.Height)));
        }
        secondClient.ShowPanel();
        return secondClient;
    }
    private string? DualSetupError()
    {
        if(licenseBlocked) return "Lisans gecersiz.";
        if(cancellation!=null) return "Client zaten calisiyor; once durdurun.";
        if(configuring) return "Koordinat secimi devam ediyor.";
        if(!baitPoints.Any(p=>p.HasValue)) return "En az bir yem secin.";
        if(!DualWindow.TryBounds(gameHandle,out var b) || b.Size!=gameSize ||
            DualWindow.ProcessId(gameHandle)!=gamePid) return "Oyun penceresini yeniden secin.";
        if(!b.Contains(new Rectangle(b.X+fishOrigin.X,b.Y+fishOrigin.Y,100,100)))
            return "Balik algilama alanini yeniden secin.";
        return null;
    }
    private async Task StartBothAsync()
    {
        if(clientNo!=1 || dualStarting || IsDisposed || licenseBlocked || fishSelectionActive) return;
        var other=secondClient;
        if(other==null || other.IsDisposed)
        {
            OpenSecond();
            MessageBox.Show("Once CLIENT 2 pencere, yem ve balik alanini ayarlayin.");
            return;
        }
        string? e1=DualSetupError(),e2=other.DualSetupError();
        if(e1!=null || e2!=null || gameHandle==other.gameHandle)
        {
            MessageBox.Show(e1!=null?"CLIENT 1: "+e1:e2!=null?"CLIENT 2: "+e2:
                "Iki farkli oyun penceresi secilmeli.");
            return;
        }
        dualStarting=true; other.dualStarting=true;
        bool success=false;
        try
        {
            status.Text="Iki client baslatiliyor...";
            other.status.Text="Iki client baslatiliyor...";
            other.WindowState=FormWindowState.Minimized;
            WindowState=FormWindowState.Minimized;
            await Task.Delay(500);
            if(IsDisposed || other.IsDisposed || DualWindow.Emergency) return;
            e1=DualSetupError(); e2=other.DualSetupError();
            if(e1!=null || e2!=null)
            {
                MessageBox.Show(e1!=null?"CLIENT 1: "+e1:"CLIENT 2: "+e2);
                return;
            }
            if(!DualWindow.TryBounds(gameHandle,out var b1) ||
               !DualWindow.TryBounds(other.gameHandle,out var b2) ||
               !DualWindow.Visible(gameHandle,new Rectangle(b1.X+fishOrigin.X,b1.Y+fishOrigin.Y,100,100)) ||
               !DualWindow.Visible(other.gameHandle,new Rectangle(b2.X+other.fishOrigin.X,b2.Y+other.fishOrigin.Y,100,100)))
            {
                MessageBox.Show("Iki oyun penceresi yan yana acik olmali. Balik alanlarinin uzeri kapanmamali.");
                return;
            }
            StartBot();
            if(cancellation==null) return;
            other.StartBot();
            success=other.cancellation!=null;
        }
        finally
        {
            dualStarting=false;
            other.dualStarting=false;
            if(!success && !IsDisposed)
            {
                StopBot();
                if(!other.IsDisposed) other.StopBot();
                ShowPanel();
            }
        }
    }
    private IntPtr gameHandle;
    private uint gamePid;
    private System.Drawing.Size gameSize;
    private Point fishOrigin = new(355,183);
    private bool configuring;
    private readonly System.Windows.Forms.Timer emergencyTimer = new() { Interval=100 };
    private readonly Button selectWindow = new() { Text="Pencere sec (3 sn)", Width=400, Height=34 };
    private readonly Button selectFish = new() { Text="Balik simgesi merkezini sec (5 sn)", Width=400, Height=34 };
    private void Post(Action action)
    {
        if(IsDisposed || Disposing || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => { if(!IsDisposed && !Disposing) action(); })); }
        catch(InvalidOperationException) { }
    }
    private static bool fishSelectionActive;
    private readonly Label calibrationStatus = new() { Text="Balik alani: 100 x 100", AutoSize=false, Width=400, Height=52, ForeColor=Color.LightSkyBlue };
    private readonly PictureBox calibrationPreview = new() { Width=160, Height=160, SizeMode=PictureBoxSizeMode.Zoom, BackColor=Color.Black, BorderStyle=BorderStyle.FixedSingle };
    private void CalibrationMessage(string message)
    {
        if(IsDisposed || Disposing) return;
        status.Text=message;
        calibrationStatus.Text=message;
    }
    private bool CanConfigure() => !licenseBlocked && cancellation==null && !configuring && !dualStarting && !fishSelectionActive && !DualWindow.AnyRunning;
    private async Task PickWindowAsync()
    {
        if(!CanConfigure()) { MessageBox.Show("Once iki client'i de durdurun."); return; }
        configuring=true;
        try
        {
            status.Text="3 sn: fareyi oyun penceresine goturun.";
            await Task.Delay(3000);
            if(IsDisposed) return;
            var h=DualWindow.At(Cursor.Position);
            if(!DualWindow.CanSelect(h) || !DualWindow.TryBounds(h,out var b))
                { status.Text="Gecerli oyun penceresi secilmedi."; return; }
            gameHandle=h; gamePid=DualWindow.ProcessId(h); gameSize=b.Size;
            gameWindowTitle.Text=DualWindow.Title(h)+" ["+h.ToInt64().ToString("X")+"]";
            status.Text="Pencere secildi. Yemleri ve ROI'yi kontrol edin.";
        }
        finally { configuring=false; }
    }
    private async Task PickFishAsync()
    {
        if(!CanConfigure() || gameHandle==IntPtr.Zero) { MessageBox.Show("Iki client durmus olmali; once pencereyi secin."); return; }
        var main=clientNo==1?this:primaryClient;
        var panels=new[] { main, main?.secondClient, this }.Where(f=>f!=null && !f.IsDisposed).Distinct().ToArray();
        var states=panels.Select(f=>(Form:f!,State:f!.WindowState)).ToArray();
        configuring=true;
        fishSelectionActive=true;
        try
        {
            if(!DualWindow.TryBounds(gameHandle,out var before) || before.Size!=gameSize || DualWindow.ProcessId(gameHandle)!=gamePid)
            {
                CalibrationMessage("Oyun penceresini yeniden secin.");
                return;
            }
            CalibrationMessage("5 saniye: fareyi balik simgesinin merkezine goturun.");
            DualWindow.BringForCalibration(gameHandle);
            foreach(var f in states) f.Form.WindowState=FormWindowState.Minimized;
            DualWindow.BringForCalibration(gameHandle);
            await Task.Delay(5000);
            if(IsDisposed || Disposing || licenseBlocked) return;
            var p=Cursor.Position;
            if(!DualWindow.TryBounds(gameHandle,out var b) || b.Size!=gameSize ||
                DualWindow.ProcessId(gameHandle)!=gamePid || DualWindow.At(p)!=gameHandle)
            {
                CalibrationMessage("Secim basarisiz: fare secilen oyun penceresinde olmali.");
                return;
            }
            var roi=new Rectangle(p.X-50,p.Y-50,100,100);
            if(!DualWindow.Visible(gameHandle,roi))
            {
                CalibrationMessage("100x100 alan oyun penceresi icinde ve gorunur olmali.");
                return;
            }
            using var sample=new Bitmap(100,100);
            using(var g=Graphics.FromImage(sample)) g.CopyFromScreen(roi.Location,Point.Empty,sample.Size);
            if(!DualWindow.Visible(gameHandle,roi))
            {
                CalibrationMessage("Goruntu kapandi. Tekrar secin.");
                return;
            }
            var newOrigin=new Point(roi.X-b.X,roi.Y-b.Y);
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath+".roi",$"{newOrigin.X},{newOrigin.Y}");
            fishOrigin=newOrigin;
            var oldPreview=calibrationPreview.Image;
            calibrationPreview.Image=new Bitmap(sample);
            oldPreview?.Dispose();
            CalibrationMessage($"Balik alani kaydedildi: X={fishOrigin.X} Y={fishOrigin.Y} (100x100)");
        }
        catch(Exception ex) { CalibrationMessage("Secim hatasi: "+ex.Message); }
        finally
        {
            try
            {
                foreach(var f in states) if(!f.Form.IsDisposed && !f.Form.Disposing) f.Form.WindowState=f.State;
                if(!IsDisposed && !Disposing) ShowPanel();
            }
            finally { configuring=false; fishSelectionActive=false; }
        }
    }
    private int currentBaitIndex = 0;
    private int[] baitUseCounts = new int[5];
    private CancellationTokenSource? cancellation;
    private readonly List<Mat> templates = new();

    public MainForm(int clientNo=1, MainForm? primaryClient=null)
    {
        this.clientNo=clientNo;
        this.primaryClient=primaryClient;
        settingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Metin2BalikBot",$"dual-v1-client-{clientNo}-bait.json");
        try
        {
            var xy=File.ReadAllText(settingsPath+".roi").Split(',');
            if(xy.Length==2 && int.TryParse(xy[0],out int x) && int.TryParse(xy[1],out int y)) fishOrigin=new Point(x,y);
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    StyleActionButtons();
        Text = $"METIN2 FISHING DUAL | CLIENT {clientNo}";
        BackColor = Color.FromArgb(13, 20, 35);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new System.Drawing.Size(500, 720);
MinimumSize = new System.Drawing.Size(500, 600);
ForeColor = Color.White;
        LoadBaitSettings();
        baitLabel.Text = "Ana yem: " +
    (baitPoints[0]?.ToString() ?? "Seçilmedi") +
    " | Yedek: " +
    string.Join(", ", baitPoints.Skip(1).Select(p => p?.ToString() ?? "Seçilmedi"));
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var title = new Label { Text = "METİN2 BALIK BOTU", Font = new Font("Segoe UI", 15, FontStyle.Bold), AutoSize = true };
        var subtitle = new Label { Text = "", AutoSize = true };
        var timeoutLabel = new Label { Text = "Balık bekleme süresi (sn):", AutoSize = true };
        var thresholdLabel = new Label { Text = "Simge algılama hassasiyeti (%):", AutoSize = true };
        var tabs = new TabControl
{
    Dock = DockStyle.Fill
};
tabs.Font = new Font("Segoe UI", 10, FontStyle.Bold);
tabs.ItemSize = new System.Drawing.Size(145, 42);
tabs.Padding = new Point(18, 7);
tabs.SizeMode = TabSizeMode.Fixed;
tabs.Appearance = TabAppearance.FlatButtons;
tabs.HotTrack = true;
tabs.DrawMode = TabDrawMode.OwnerDrawFixed;

tabs.DrawItem += (sender, e) =>
{
    bool selected = e.Index == tabs.SelectedIndex;

    using var brush = new SolidBrush(
        selected
            ? Color.FromArgb(0, 110, 180)
            : Color.FromArgb(25, 35, 55)
    );
     e.Graphics.FillRectangle(brush, e.Bounds);

    TextRenderer.DrawText(
        e.Graphics,
        tabs.TabPages[e.Index].Text,
        tabs.Font,
        e.Bounds,
        Color.White,
        TextFormatFlags.HorizontalCenter |
        TextFormatFlags.VerticalCenter
    );
};

tabs.SelectedIndexChanged += (sender, e) =>
{
    tabs.Invalidate();
};
var generalTab = new TabPage("🏠 GENEL");
var baitTab = new TabPage("🎣 YEM AYARLARI");
var settingsTab = new TabPage("⚙ AYARLAR");

generalTab.ForeColor = Color.White;
baitTab.ForeColor = Color.White;
settingsTab.ForeColor = Color.White;

tabs.TabPages.Add(generalTab);
tabs.TabPages.Add(baitTab);
tabs.TabPages.Add(settingsTab);
generalTab.BackColor = Color.FromArgb(13, 20, 35);
baitTab.BackColor = Color.FromArgb(13, 20, 35);
settingsTab.BackColor = Color.FromArgb(13, 20, 35);
generalTab.Padding = new Padding(12);
baitTab.Padding = new Padding(12);
settingsTab.Padding = new Padding(12);
       var controls = new FlowLayoutPanel
{
    Dock = DockStyle.Fill,
    BackColor = Color.FromArgb(13, 20, 35),
    FlowDirection = FlowDirection.TopDown,
    Padding = new Padding(16),
    WrapContents = false
};
title.ForeColor = Color.DeepSkyBlue;
title.BackColor = Color.FromArgb(13, 20, 35);
title.Font = new Font("Segoe UI", 24, FontStyle.Bold);
title.Margin = new Padding(5, 10, 5, 8);

subtitle.ForeColor = Color.LightGray;
subtitle.Margin = new Padding(5, 0, 5, 12);
subtitle.Font = new Font("Segoe UI", 11, FontStyle.Regular);
subtitle.ForeColor = Color.Silver;

baitCounterLabel.ForeColor = Color.LightSkyBlue;
baitCounterLabel.Font = new Font("Segoe UI", 11, FontStyle.Bold);
baitCounterLabel.BackColor = Color.FromArgb(20, 65, 100);
baitCounterLabel.Padding = new Padding(8);
baitCounterLabel.BorderStyle = BorderStyle.FixedSingle;
baitCounterLabel.TextAlign = ContentAlignment.MiddleCenter;
baitCounterLabel.MinimumSize = new System.Drawing.Size(220, 38);
baitCounterLabel.Cursor = Cursors.Hand;
baitCounterLabel.AutoSize = true;
baitCounterLabel.Font = new Font("Segoe UI", 10, FontStyle.Bold);
controls.Controls.Add(title);
controls.Controls.Add(subtitle);
controls.Controls.Add(baitCounterLabel);
var windowTitleLabel = new Label
{
    Text = "Metin2 Oyun Penceresi Adı:",
    AutoSize = true,
    ForeColor = Color.White,
    Font = new Font("Segoe UI", 10, FontStyle.Bold),
    Margin = new Padding(5, 12, 5, 5)
};

gameWindowTitle.Margin = new Padding(5, 3, 5, 8);
gameWindowTitle.BackColor = Color.FromArgb(25, 35, 55);
gameWindowTitle.ForeColor = Color.White;

controls.Controls.Add(windowTitleLabel);
gameWindowTitle.ReadOnly=true;
controls.AutoScroll=true;
controls.Controls.Add(gameWindowTitle);
controls.Controls.Add(selectWindow);
selectWindow.Click += async (_,_) => await PickWindowAsync();

var statusPanel = new Panel
{
    Width = 430,
    BorderStyle = BorderStyle.None,
    Height = 55,
    BackColor = Color.FromArgb(15, 55, 85),
    Padding = new Padding(12),
    Margin = new Padding(5, 15, 5, 15)
};

statusPanel.BackColor = Color.FromArgb(0, 110, 180);

statusPanel.Paint += (sender, e) =>
{
    e.Graphics.SmoothingMode =
        System.Drawing.Drawing2D.SmoothingMode.None;

    using var pen = new Pen(Color.FromArgb(57, 255, 20), 5);

    e.Graphics.DrawRectangle(
        pen,
        3,
        3,
        statusPanel.Width - 6,
        statusPanel.Height - 6
    );
};

status.Font = new Font("Segoe UI", 13, FontStyle.Bold);
status.ForeColor = Color.LimeGreen;
status.BackColor = Color.Transparent;
status.BorderStyle = BorderStyle.None;
status.Dock = DockStyle.Fill;
status.TextAlign = ContentAlignment.MiddleCenter;

statusPanel.Controls.Add(status);
controls.Controls.Add(statusPanel);

var buttons = new FlowLayoutPanel
{
    AutoSize = true,
    BackColor = Color.FromArgb(13, 20, 35),
    Padding = new Padding(12),
    Margin = new Padding(5, 10, 5, 10)
};
buttons.FlowDirection = FlowDirection.LeftToRight;
buttons.WrapContents = false;
buttons.Controls.Add(start);
buttons.Controls.Add(stop);
start.Margin = new Padding(8);
stop.Margin = new Padding(8);
buttons.Padding = new Padding(10);
buttons.Margin = new Padding(5, 15, 5, 15);
controls.Controls.Add(buttons);
var hotkeyLabel = new Label
{
    Text = "Durdur: F8 | Acil durdurma: fareyi sol üst köşeye götür",
    Font = new Font("Segoe UI", 9, FontStyle.Bold),
    ForeColor = Color.LightSkyBlue,
    BackColor = Color.FromArgb(0, 110, 180),
    Padding = new Padding(8),
    Margin = new Padding(5, 12, 5, 5),
    AutoSize = true
};

hotkeyLabel.Paint += (sender, e) =>
{
    using var pen = new Pen(Color.DeepSkyBlue, 2);
    e.Graphics.DrawRectangle(
        pen,
        0,
        0,
        hotkeyLabel.Width - 1,
        hotkeyLabel.Height - 1
    );
};

var bottomPanel = new Panel
{
    Dock = DockStyle.Bottom,
    Height = 70,
    BackColor = Color.FromArgb(13, 20, 35)
};

licenseLabel.Dock = DockStyle.None;
licenseLabel.Location = new Point(10, 3);
licenseLabel.Width = 470;

hotkeyLabel.Dock = DockStyle.None;
hotkeyLabel.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
hotkeyLabel.Location = new Point(16, 34);

bottomPanel.Controls.Add(licenseLabel);
bottomPanel.Controls.Add(hotkeyLabel);

controls.Dock = DockStyle.Fill;

generalTab.Controls.Add(controls);
generalTab.Controls.Add(bottomPanel);
status.Text = "● BOT HAZIR";
status.ForeColor = Color.LightSkyBlue;
statusPanel.BackColor = Color.FromArgb(25, 45, 75);

// YEM AYARLARI SEKME
var baitControls = new FlowLayoutPanel
{
    Dock = DockStyle.Fill,
    FlowDirection = FlowDirection.TopDown,
    Padding = new Padding(16),
    WrapContents = false
};

for (int i = 0; i < chooseBaitButtons.Length; i++)
{
  var baitCard = new Panel
{
    Width = 420,
    Height = 90,
    BackColor = Color.FromArgb(18, 28, 48),
    BorderStyle = BorderStyle.FixedSingle,
    Padding = new Padding(10),
    Margin = new Padding(6)
};

baitCard.Paint += (sender, e) =>
{
    using var pen = new Pen(Color.FromArgb(0, 170, 255), 2);
    e.Graphics.DrawRectangle(
        pen,
        0,
        0,
        baitCard.Width - 1,
        baitCard.Height - 1
    );
};
chooseBaitButtons[i].BackColor = Color.FromArgb(35, 65, 100);
chooseBaitButtons[i].ForeColor = Color.White;
chooseBaitButtons[i].FlatStyle = FlatStyle.Flat;
chooseBaitButtons[i].Font = new Font("Segoe UI Semibold", 9, FontStyle.Bold);
chooseBaitButtons[i].FlatAppearance.BorderColor = Color.DeepSkyBlue;
chooseBaitButtons[i].FlatAppearance.BorderSize = 1;
chooseBaitButtons[i].FlatAppearance.BorderSize = 2;
chooseBaitButtons[i].FlatAppearance.BorderColor = Color.DeepSkyBlue;
chooseBaitButtons[i].FlatAppearance.MouseOverBackColor =
    Color.FromArgb(25, 120, 180);

chooseBaitButtons[i].FlatAppearance.MouseDownBackColor =
    Color.FromArgb(15, 85, 135);
chooseBaitButtons[i].Cursor = Cursors.Hand;
var baitTitle = new Label
{
    Text = i == 0 ? "ANA YEM" : $"YEDEK YEM {i}",
    ForeColor = Color.DeepSkyBlue,
    Font = new Font("Segoe UI", 9, FontStyle.Bold),
    AutoSize = true,
    Location = new Point(10, 5)
};

baitCard.Controls.Add(baitTitle);
chooseBaitButtons[i].Location = new Point(10, 28);
chooseBaitButtons[i].Width = 145;
chooseBaitButtons[i].Height = 38;
    baitCard.Controls.Add(chooseBaitButtons[i]);

    baitCoordinateLabels[i].Location = new Point(165, 10);
    baitCoordinateLabels[i].ForeColor = Color.LightSkyBlue;
    baitCoordinateLabels[i].BackColor = Color.FromArgb(18, 28, 48);
baitCoordinateLabels[i].Font = new Font("Consolas", 9, FontStyle.Bold);
baitCoordinateLabels[i].Font = new Font("Segoe UI", 9, FontStyle.Bold);
    baitCard.Controls.Add(baitCoordinateLabels[i]);
   baitStatusLabels[i].Text = baitPoints[i].HasValue ? "● SEÇİLDİ" : "○ SEÇİLMEDİ";
   baitStatusLabels[i].Font = new Font("Segoe UI", 9, FontStyle.Bold);
baitStatusLabels[i].BackColor = Color.FromArgb(18, 28, 48);
baitStatusLabels[i].ForeColor = baitPoints[i].HasValue ? Color.LightGreen : Color.Gray;
baitStatusLabels[i].Location = new Point(165, 40);

baitCard.Controls.Add(baitStatusLabels[i]);

    baitControls.Controls.Add(baitCard);
}
baitLabel.ForeColor = Color.DeepSkyBlue;
baitLabel.BackColor = Color.FromArgb(18, 28, 48);
baitLabel.Font = new Font("Segoe UI", 9, FontStyle.Bold);
baitLabel.Padding = new Padding(8);
baitLabel.AutoSize = true;
baitControls.Controls.Add(baitLabel);
baitTab.Controls.Add(baitControls);

// AYARLAR SEKME
var settingsControls = new FlowLayoutPanel
{
    Dock = DockStyle.Fill,
    BackColor = Color.FromArgb(13, 20, 35),
    FlowDirection = FlowDirection.TopDown,
    Padding = new Padding(16),
    WrapContents = false
};
timeoutLabel.ForeColor = Color.White;
thresholdLabel.ForeColor = Color.White;

timeoutLabel.Font = new Font("Segoe UI", 10, FontStyle.Bold);
thresholdLabel.Font = new Font("Segoe UI", 10, FontStyle.Bold);
timeout.BackColor = Color.FromArgb(25, 40, 65);
timeout.ForeColor = Color.White;
timeout.Font = new Font("Segoe UI", 10, FontStyle.Bold);

threshold.BackColor = Color.FromArgb(25, 40, 65);
threshold.ForeColor = Color.White;
threshold.Font = new Font("Segoe UI", 10, FontStyle.Bold);
settingsControls.Controls.Add(timeoutLabel);
settingsControls.Controls.Add(timeout);
settingsControls.Controls.Add(thresholdLabel);
settingsControls.Controls.Add(threshold);
settingsControls.Controls.Add(selectFish);
settingsControls.Controls.Add(calibrationStatus);
settingsControls.Controls.Add(calibrationPreview);
settingsControls.AutoScroll=true;
selectFish.Click += async (_,_) => await PickFishAsync();
if(clientNo==1)
{
    var openSecond=new Button { Text="CLIENT 2 panelini ac", Width=400, Height=40 };
    settingsControls.Controls.Add(openSecond);
    openSecond.Click += (_,_) => OpenSecond();
}
emergencyTimer.Tick += (_,_) => { if(cancellation!=null && DualWindow.Emergency) StopBot(); };
emergencyTimer.Start();

settingsTab.Controls.Add(settingsControls);

Controls.Add(tabs);
var nav=new FlowLayoutPanel
{
    Dock=DockStyle.Top, Height=76, Padding=new Padding(6),
    WrapContents=true, BackColor=Color.FromArgb(25,35,55)
};
var switchPanel=new Button
{
    Text=clientNo==1?"CLIENT 2 >":"< CLIENT 1",
    Width=150, Height=29, ForeColor=Color.White, BackColor=Color.FromArgb(35,65,100),
    FlatStyle=FlatStyle.Flat
};
switchPanel.Click+=(_,_)=>{ if(clientNo==1) OpenSecond(); else primaryClient?.ShowPanel(); };
var startBoth=new Button
{
    Text="IKI CLIENT BASLAT", Width=170, Height=29, ForeColor=Color.White,
    BackColor=Color.FromArgb(25,160,95), FlatStyle=FlatStyle.Flat
};
startBoth.Click+=async (_,_)=>{ if(clientNo==1) await StartBothAsync(); else if(primaryClient!=null) await primaryClient.StartBothAsync(); };
var stopBoth=new Button
{
    Text="IKI CLIENT DURDUR", Width=170, Height=29, ForeColor=Color.White,
    BackColor=Color.FromArgb(190,45,55), FlatStyle=FlatStyle.Flat
};
stopBoth.Click+=(_,_)=>{
    var main=clientNo==1?this:primaryClient;
    main?.StopBot(); main?.secondClient?.StopBot();
};
nav.Controls.Add(switchPanel);
nav.Controls.Add(startBoth);
nav.Controls.Add(stopBoth);
Controls.Add(nav);

        for (int i = 0; i < chooseBaitButtons.Length; i++)
{

    int index = i;

    chooseBaitButtons[i].Click += async (_, _) =>
    {
        if(!CanConfigure() || gameHandle==IntPtr.Zero) { MessageBox.Show("Iki client'i durdurup once oyun penceresini secin."); return; }
        configuring=true;
        try
        {
            status.Text = "3 saniye icinde yem kutusunun ortasina fareyi getir...";
            await Task.Delay(3000);
            if(IsDisposed) return;
            var p=Cursor.Position;
            if(!DualWindow.TryBounds(gameHandle,out var b) || b.Size!=gameSize || DualWindow.At(p)!=gameHandle)
                { status.Text="Yem bu oyun penceresinde degil."; return; }
            baitPoints[index] = new Point(p.X-b.X,p.Y-b.Y);
        }
        finally { configuring=false; }
        SaveBaitSettings();
        baitCoordinateLabels[index].Text =
    $"Koordinat: X={baitPoints[index]!.Value.X}, Y={baitPoints[index]!.Value.Y}";
    baitStatusLabels[index].Text = "● SEÇİLDİ";
baitStatusLabels[index].ForeColor = Color.LightGreen;

        baitLabel.Text = "Ana yem: " +
            (baitPoints[0]?.ToString() ?? "Seçilmedi") +
            " | Yedek: " +
            string.Join(", ", baitPoints.Skip(1).Select(p => p?.ToString() ?? "Seçilmedi"));

        status.Text = $"{chooseBaitButtons[index].Text} konumu kaydedildi";
    };
}
        start.Click += (_, _) => { if(!dualStarting) StartBot(); };
        stop.Click += (_, _) => StopBot();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.F8) StopBot(); };
           FormClosing += (_, _) =>
        {
            cancellation?.Cancel();

            licenseTimer.Stop();
            licenseDisplayTimer.Stop();

            emergencyTimer.Stop();
            calibrationPreview.Image?.Dispose();
            secondClient?.Close();
            if(cancellation==null)
            {
                foreach(var image in templates) image.Dispose();
                templates.Clear();
            }
        };

        Shown += async (_, _) =>
        {
            try
            {
                savedLicenseCode = LicenseService.LoadSavedLicense();
            }
            catch
            {
                BlockLicense("LİSANS DOSYASI OKUNAMADI");
                return;
            }

            await CheckLicenseAsync();

            if (!licenseBlocked)
            {
                licenseTimer.Start();
                licenseDisplayTimer.Start();
            }
        };

        licenseTimer.Tick += async (_, _) =>
        {
            await CheckLicenseAsync();
        };

        licenseDisplayTimer.Tick += (_, _) =>
        {
            UpdateLicenseDisplay();
        };
    }

    private async Task CheckLicenseAsync()
    {
        if (licenseCheckRunning || licenseBlocked || IsDisposed)
            return;

        licenseCheckRunning = true;

        try
        {
            var result = await LicenseService.CheckAsync(
                savedLicenseCode,
                LicenseService.GetMachineId());

            if (IsDisposed || licenseBlocked)
                return;

            if (result.IsTemporaryError)
            {
                licenseLabel.Text = lifetimeLicense
                    ? "SÜRESİZ LİSANS | Sunucu bağlantısı bekleniyor"
                    : "LİSANS | Sunucu kontrolü bekleniyor";
                return;
            }

            if (!result.IsValid)
            {
                BlockLicense("LİSANS GEÇERSİZ VEYA İPTAL EDİLMİŞ");
                return;
            }

            lifetimeLicense = result.IsLifetime;
            licenseExpiresAt = result.ExpiresAt;

            if (!lifetimeLicense && !licenseExpiresAt.HasValue)
            {
                licenseLabel.Text = "LİSANS BİLGİSİ BEKLENİYOR";
                return;
            }

            UpdateLicenseDisplay();
        }
        catch
        {
            licenseLabel.Text = lifetimeLicense
                ? "SÜRESİZ LİSANS | Sunucu bağlantısı bekleniyor"
                : "LİSANS | Sunucu kontrolü bekleniyor";
        }
        finally
        {
            licenseCheckRunning = false;
        }
    }

    private void UpdateLicenseDisplay()
    {
        if (lifetimeLicense)
        {
            licenseLabel.Text = "SÜRESİZ LİSANS";
            return;
        }

        if (!licenseExpiresAt.HasValue)
            return;

        TimeSpan remaining =
            licenseExpiresAt.Value - DateTimeOffset.UtcNow;

        if (remaining <= TimeSpan.Zero)
        {
            BlockLicense("LİSANS SÜRESİ DOLDU");
            return;
        }

        licenseLabel.Text =
            $"LİSANS KALAN SÜRE: {remaining.Days} GÜN " +
            $"{remaining.Hours} SAAT {remaining.Minutes} DK";
    }

    private void BlockLicense(string message)
    {
        if (licenseBlocked)
            return;

        licenseBlocked = true;

        licenseTimer.Stop();
        licenseDisplayTimer.Stop();

        StopBot();
        if(secondClient!=null && !secondClient.IsDisposed) secondClient.BlockLicense(message);

        start.Enabled = false;

        foreach (var button in chooseBaitButtons)
            button.Enabled = false;

        licenseLabel.Text = message;

        status.Text = "● LİSANS GEÇERSİZ";
        status.ForeColor = Color.OrangeRed;

        MessageBox.Show(
            this,
            "Lisansınız geçerli değil veya kullanım süresi dolmuş.",
            "Lisans Kontrolü",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void SaveBaitSettings()
{
    Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);

    var data = baitPoints.Select(p => p.HasValue
        ? new int[] { p.Value.X, p.Value.Y }
        : null).ToArray();

    File.WriteAllText(
        settingsPath,
        System.Text.Json.JsonSerializer.Serialize(data));
}
private void LoadBaitSettings()
{
    if (!File.Exists(settingsPath))
        return;

    try
{
    var data = System.Text.Json.JsonSerializer
        .Deserialize<int[]?[]>(File.ReadAllText(settingsPath));

    if (data == null || data.Length != baitPoints.Length)
        return;

    for (int i = 0; i < baitPoints.Length; i++)
    {
        if (data[i] != null && data[i]!.Length >= 2)
        {
            baitPoints[i] = new Point(data[i]![0], data[i]![1]);

            baitCoordinateLabels[i].Text =
                $"Koordinat: X={baitPoints[i]!.Value.X}, Y={baitPoints[i]!.Value.Y}";
        }
    }
}
catch
{
    MessageBox.Show("Yem konumları yüklenemedi.");
}
}
   private void StartBot()
{
    if(licenseBlocked || cancellation!=null || configuring || fishSelectionActive) return;
    if(!baitPoints.Any(p=>p.HasValue)) { MessageBox.Show("Once en az bir yem secin."); return; }
    if(!DualWindow.TryBounds(gameHandle,out var bounds) || bounds.Size!=gameSize || DualWindow.ProcessId(gameHandle)!=gamePid)
        { MessageBox.Show("Once oyun penceresini yeniden secin."); return; }
    var roi=new Rectangle(bounds.X+fishOrigin.X,bounds.Y+fishOrigin.Y,100,100);
    if(!DualWindow.Visible(gameHandle,roi)) { MessageBox.Show("Balik alani kapali. Pencereleri yan yana acik birakin."); return; }
    if(!DualWindow.Claim(gameHandle)) { MessageBox.Show("Bu oyun penceresi diger client tarafindan kullaniliyor."); return; }
    try
    {
        foreach(var image in templates) image.Dispose();
        templates.Clear();
        for(int i=1;i<=6;i++)
        {
            string path=Path.Combine(AppContext.BaseDirectory,$"balik{i}.png");
            var image=Cv2.ImRead(path,ImreadModes.Color);
            if(image.Empty()) { image.Dispose(); throw new IOException("Balik sablonu okunamadi: "+path); }
            templates.Add(image);
        }
        int waitSeconds=(int)timeout.Value;
        double minScore=(double)threshold.Value/100.0;
        currentBaitIndex=Array.FindIndex(baitPoints,p=>p.HasValue);
        baitUseCounts=new int[5];
        var cts=new CancellationTokenSource(); cancellation=cts;
        start.Enabled=false; stop.Enabled=true; selectWindow.Enabled=false; selectFish.Enabled=false;
        foreach(var button in chooseBaitButtons) button.Enabled=false;
        status.Text="BOT CALISIYOR"; status.ForeColor=Color.LightGreen;
        _=Task.Run(()=>BotLoop(cts,waitSeconds,minScore));
    }
    catch(Exception ex)
    {
        DualWindow.Release(gameHandle);
        foreach(var image in templates) image.Dispose(); templates.Clear();
        MessageBox.Show(ex.Message);
    }
}
private void StopBot()
{
    cancellation?.Cancel();
    stop.Enabled=false;
    if(cancellation!=null) status.Text="Durduruluyor...";
}
private bool FindBite(double minScore)
{
    if(!DualWindow.TryBounds(gameHandle,out var b) || b.Size!=gameSize || DualWindow.ProcessId(gameHandle)!=gamePid)
        throw new InvalidOperationException("Oyun penceresi kapandi veya boyutu degisti.");
    var roi=new Rectangle(b.X+fishOrigin.X,b.Y+fishOrigin.Y,100,100);
    if(!DualWindow.Visible(gameHandle,roi))
        throw new InvalidOperationException("Balik alani kapali; iki pencere de gorunur olmali.");
    using var bmp=new Bitmap(100,100);
    using(var g=Graphics.FromImage(bmp)) g.CopyFromScreen(roi.Location,Point.Empty,bmp.Size);
    if(!DualWindow.Visible(gameHandle,roi)) return false;
    using var croppedScreen=BitmapConverter.ToMat(bmp);
    using var screenGray = new Mat();

   if (croppedScreen.Channels() == 4)
    Cv2.CvtColor(croppedScreen, screenGray, ColorConversionCodes.BGRA2GRAY);
else if (croppedScreen.Channels() == 3)
    Cv2.CvtColor(croppedScreen, screenGray, ColorConversionCodes.BGR2GRAY);
else
    croppedScreen.CopyTo(screenGray);

    double bestScore = 0;
    OpenCvSharp.Point bestLocation = new OpenCvSharp.Point(0, 0);

    foreach (var template in templates)
{
    

    using var templateGray = new Mat();

    if (template.Channels() == 4)
            Cv2.CvtColor(template, templateGray, ColorConversionCodes.BGRA2GRAY);
        else if (template.Channels() == 3)
            Cv2.CvtColor(template, templateGray, ColorConversionCodes.BGR2GRAY);
        else
            template.CopyTo(templateGray);

        if (screenGray.Width < templateGray.Width ||
            screenGray.Height < templateGray.Height)
            continue;

        using var result = new Mat();

        Cv2.MatchTemplate(
            screenGray,
            templateGray,
            result,
            TemplateMatchModes.CCoeffNormed);

        Cv2.MinMaxLoc(
            result,
            out _,
            out double max,
            out _,
            out OpenCvSharp.Point maxLocation);

        if (max > bestScore)
        {
            bestScore = max;
            bestLocation = maxLocation;
        }
    }
Post(()=>status.Text=$"Skor: {bestScore*100:F1}% | Client {clientNo}");
    return bestScore>=minScore;
}
private async Task BotLoop(CancellationTokenSource cts,int waitSeconds,double minScore)
{
    var token=cts.Token;
    string final="BOT DURDURULDU";
    try
    {
        while(!token.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
            if(DualWindow.Emergency) break;
            int i=currentBaitIndex;
            if(i<0 || !baitPoints[i].HasValue) { final="Yem kalmadi"; break; }
            await DualWindow.SendAsync(gameHandle,gamePid,gameSize,baitPoints[i]!.Value,token);
            int count=++baitUseCounts[i];
            Post(()=>baitCounterLabel.Text=$"Yem {i+1} | Kullanim: {count}/200");
            await Task.Delay(5000,token);
            await DualWindow.SendAsync(gameHandle,gamePid,gameSize,null,token);
            var deadline=DateTime.UtcNow.AddSeconds(waitSeconds);
            bool found=false;
            while(DateTime.UtcNow<deadline)
            {
                token.ThrowIfCancellationRequested();
                if(DualWindow.Emergency) throw new OperationCanceledException();
                if(FindBite(minScore))
                {
                    await Task.Delay(3000,token);
                    await DualWindow.SendAsync(gameHandle,gamePid,gameSize,null,token);
                    found=true; break;
                }
                await Task.Delay(150,token);
            }
            Post(()=>status.Text=found?"Balik cekildi - yeni dongu":"Balik bulunamadi - yeni dongu");
            await Task.Delay(500,token);
            if(count>=200)
            {
                currentBaitIndex=-1;
                for(int n=i+1;n<baitPoints.Length;n++) if(baitPoints[n].HasValue) { currentBaitIndex=n; break; }
                if(currentBaitIndex<0) { final="Tum secili yemler kullanildi"; break; }
            }
        }
    }
    catch(OperationCanceledException) { }
    catch(Exception ex) { final="HATA: "+ex.Message; }
    finally
    {
        foreach(var image in templates) image.Dispose(); templates.Clear();
        DualWindow.Release(gameHandle);
        Post(()=>{
            if(cancellation!=cts) return;
            cancellation=null; cts.Dispose();
            start.Enabled=!licenseBlocked; stop.Enabled=false;
            selectWindow.Enabled=!licenseBlocked; selectFish.Enabled=!licenseBlocked;
            foreach(var button in chooseBaitButtons) button.Enabled=!licenseBlocked;
            if(!licenseBlocked) status.Text=final;
        });
    }
}
}

internal static class NativeInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll")]
private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

[DllImport("user32.dll", CharSet = CharSet.Unicode)]
private static extern int GetWindowText(
    IntPtr hWnd,
    System.Text.StringBuilder text,
    int count);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

  public static bool ActivateGameWindow(string windowTitle)
{
    if (string.IsNullOrWhiteSpace(windowTitle))
        return false;

    IntPtr foundWindow = IntPtr.Zero;

    EnumWindows((hWnd, lParam) =>
    {
        System.Text.StringBuilder title = new System.Text.StringBuilder(512);

        GetWindowText(hWnd, title, title.Capacity);

        if (title.ToString().Contains(
            windowTitle.Trim(),
            StringComparison.OrdinalIgnoreCase))
        {
            foundWindow = hWnd;
            return false;
        }

        return true;
    }, IntPtr.Zero);

    if (foundWindow == IntPtr.Zero)
        return false;

    ShowWindow(foundWindow, 9);
    return SetForegroundWindow(foundWindow);
}

public static void BringGameToFront(string windowTitle)
{
    ActivateGameWindow(windowTitle);
}

    public static void RightClick(Point p,IntPtr expected,CancellationToken token)
    {
        Point oldPosition = Cursor.Position;
        int steps = 10;

        for (int i = 1; i <= steps; i++)
        {
            int x = oldPosition.X + (p.X - oldPosition.X) * i / steps;
            int y = oldPosition.Y + (p.Y - oldPosition.Y) * i / steps;

            token.ThrowIfCancellationRequested();
            if(!DualWindow.Focused(expected) || DualWindow.Emergency) throw new OperationCanceledException();
            Cursor.Position = new Point(x, y);
            Thread.Sleep(20);
        }

        var down = new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion
            {
                mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTDOWN }
            }
        };

        var up = new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion
            {
                mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTUP }
            }
        };

        token.ThrowIfCancellationRequested();
        if(!DualWindow.Focused(expected) || DualWindow.At(p)!=expected || Cursor.Position!=p || DualWindow.Emergency)
            throw new InvalidOperationException("Yem tiklama hedefi degisti.");
        if(SendInput(2, new[] { down, up }, Marshal.SizeOf<INPUT>())!=2)
        {
            SendInput(1,new[]{up},Marshal.SizeOf<INPUT>());
            throw new InvalidOperationException("Yem komutu basarisiz.");
        }

        Thread.Sleep(150);
        Cursor.Position = oldPosition;
    }

    public static void PressSpace(IntPtr expected,CancellationToken token)
    {
        var down = new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = 0x39,
                    dwFlags = 0x0008
                }
            }
        };

        var up = new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = 0x39,
                    dwFlags = 0x0008 | KEYEVENTF_KEYUP
                }
            }
        };

        token.ThrowIfCancellationRequested();
        if(!DualWindow.Focused(expected) || DualWindow.Emergency) throw new OperationCanceledException();
        if(SendInput(1,new[]{down},Marshal.SizeOf<INPUT>())!=1) throw new InvalidOperationException("SPACE komutu basarisiz.");
        try { Thread.Sleep(80); }
        finally { SendInput(1,new[]{up},Marshal.SizeOf<INPUT>()); }
    }
}
