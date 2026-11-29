using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using Point=System.Drawing.Point;
using Size=System.Drawing.Size;
namespace Metin2BalikBot;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using(var licenseForm=new LicenseForm())
        {
            if(licenseForm.ShowDialog()!=DialogResult.OK) return;
        }
        Application.Run(new MainForm());
    }
}

public sealed class MainForm : Form
{
    private static readonly Color Bg=Color.FromArgb(13,20,35);
    private static readonly Color PanelColor=Color.FromArgb(23,34,54);
    private static readonly Color Blue=Color.FromArgb(38,70,108);
    private readonly Label licenseLabel=new() { Text="Lisans kontrol ediliyor...", Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleCenter, ForeColor=Color.LightGreen };
    private readonly System.Windows.Forms.Timer licenseTimer=new() { Interval=600000 };
    private readonly System.Windows.Forms.Timer licenseDisplayTimer=new() { Interval=60000 };
    private readonly System.Windows.Forms.Timer emergencyTimer=new() { Interval=70 };
    private string savedLicenseCode="";
    private bool licenseCheckRunning, lifetimeLicense, licenseBlocked, licenseInitialized, busy, selectionCancelled, closing;
    private DateTimeOffset? licenseExpiresAt;
    private readonly ClientState first,second;
    private readonly Button start=MakeButton("BAŞLAT",Color.FromArgb(25,155,92));
    private readonly Button stop=MakeButton("DURDUR",Color.FromArgb(180,48,62));
    private readonly CheckBox useSecond=new() { Text="Client 2 aktif",Checked=true,AutoSize=true,ForeColor=Color.White };
    private readonly Label hint=new() { Text="1. Pencereleri seç  •  2. Yemleri seç  •  3. Başlat",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Color.LightSkyBlue };
    private bool Running=>first.cancellation!=null || second.cancellation!=null;
    private bool CanConfigure=>licenseInitialized && !licenseBlocked && !busy && !Running && !closing;
    private static Button MakeButton(string text,Color color)
    {
        var b=new Button { Text=text,BackColor=color,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,
            Height=38,Width=180,Font=new Font("Segoe UI",10,FontStyle.Bold),Cursor=Cursors.Hand };
        b.FlatAppearance.BorderSize=0;
        return b;
    }
    private static Label MakeLabel(string text,int height=26)
        => new() { Text=text,Height=height,Width=320,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true };
    public MainForm()
    {
        Text="METİN2 | FISHING BOT DUAL V2.0";
        BackColor=Bg; ForeColor=Color.White;
        StartPosition=FormStartPosition.CenterScreen;
        Size=new Size(850,560); MinimumSize=new Size(700,470);
        Font=new Font("Segoe UI",10);
        first=new ClientState(this,1);
        second=new ClientState(this,2);
        var root=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12),BackColor=Bg };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
        var title=new Label { Text="METİN2 BALIK BOTU  |  DUAL V2.0",Dock=DockStyle.Fill,ForeColor=Color.DeepSkyBlue,Font=new Font("Segoe UI",17,FontStyle.Bold),TextAlign=ContentAlignment.MiddleCenter };
        root.Controls.Add(title,0,0); root.Controls.Add(hint,0,1);
        var tabs=new TabControl { Dock=DockStyle.Fill };
        var main=new TabPage("GENEL") { BackColor=Bg };
        var advanced=new TabPage("GELİŞMİŞ AYARLAR") { BackColor=Bg };
        TableLayoutPanel Columns()
        {
            var p=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(8),BackColor=Bg };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            p.RowStyles.Add(new RowStyle(SizeType.Percent,100)); return p;
        }
        var cards=Columns(); cards.Controls.Add(first.BuildCard(false),0,0); cards.Controls.Add(second.BuildCard(false),1,0);
        var options=Columns(); options.Controls.Add(first.BuildCard(true),0,0); options.Controls.Add(second.BuildCard(true),1,0);
        main.Controls.Add(cards); advanced.Controls.Add(options);
        tabs.TabPages.Add(main); tabs.TabPages.Add(advanced); root.Controls.Add(tabs,0,2);
        var buttons=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.LeftToRight,WrapContents=false,Padding=new Padding(8,4,0,0),BackColor=Bg };
        start.Width=220; stop.Width=180;
        buttons.Controls.Add(start); buttons.Controls.Add(stop); buttons.Controls.Add(useSecond);
        useSecond.Margin=new Padding(16,14,0,0);
        root.Controls.Add(buttons,0,3); root.Controls.Add(licenseLabel,0,4); Controls.Add(root);
        start.Click+=async (_,_)=>await StartAllAsync();
        stop.Click+=(_,_)=>StopAll();
        useSecond.CheckedChanged+=(_,_)=>RefreshControls();
        KeyPreview=true; KeyDown+=(_,e)=>{ if(e.KeyCode==Keys.F8) StopAll(); };
        emergencyTimer.Tick+=(_,_)=>{ if((Running||busy)&&DualWindow.Emergency) StopAll(); };
        emergencyTimer.Start();
        Shown+=async (_,_)=>{
            try { savedLicenseCode=LicenseService.LoadSavedLicense(); }
            catch { BlockLicense("LİSANS DOSYASI OKUNAMADI"); return; }
            await CheckLicenseAsync();
            if(!IsDisposed && !licenseBlocked)
            {
                licenseInitialized=true; licenseTimer.Start(); licenseDisplayTimer.Start(); RefreshControls();
            }
        };
        licenseTimer.Tick+=async (_,_)=>await CheckLicenseAsync();
        licenseDisplayTimer.Tick+=(_,_)=>UpdateLicenseDisplay();
        FormClosing+=(_,_)=>{
            closing=true; StopAll();
            licenseTimer.Stop(); licenseDisplayTimer.Stop(); emergencyTimer.Stop();
            first.DisposePreview(); second.DisposePreview();
        };
        RefreshControls();
    }
    private void RefreshControls()
    {
        if(closing || IsDisposed || Disposing) return;
        start.Enabled=CanConfigure; stop.Enabled=Running||busy;
        useSecond.Enabled=CanConfigure;
        first.SetControls(CanConfigure);
        second.SetControls(CanConfigure && useSecond.Checked);
        if(licenseBlocked) hint.Text="Lisans geçersiz.";
    }
    private void StopAll()
    {
        selectionCancelled=true;
        first.Stop(); second.Stop();
        RefreshControls();
    }
    private async Task SelectAsync(ClientState client,int kind,int index=0)
    {
        if(!CanConfigure || (client==second&&!useSecond.Checked)) return;
        if(kind!=0 && !client.ValidWindow())
        {
            client.status.Text="Önce oyun penceresini seç."; return;
        }
        busy=true; selectionCancelled=false; RefreshControls();
        var previous=WindowState;
        try
        {
            int seconds=kind==2?5:3;
            client.status.Text=kind==0?"Fareyi oyun penceresine götür.":kind==1?"Fareyi yem kutusuna götür.":"Fareyi balık simgesi merkezine götür.";
            hint.Text=$"{seconds} saniye içinde fareyi hedefe götür.";
            if(kind!=0) DualWindow.BringForCalibration(client.gameHandle);
            WindowState=FormWindowState.Minimized;
            if(kind!=0) DualWindow.BringForCalibration(client.gameHandle);
            await Task.Delay(seconds*1000);
            if(selectionCancelled||closing||licenseBlocked||IsDisposed) return;
            var p=Cursor.Position;
            if(kind==0)
            {
                IntPtr h=DualWindow.At(p);
                if(!DualWindow.CanSelect(h)||!DualWindow.TryBounds(h,out var b))
                { client.status.Text="Geçerli oyun penceresi seçilmedi."; return; }
                var other=client==first?second:first;
                if(h==other.gameHandle) { client.status.Text="Bu pencere diğer client'a ait."; return; }
                client.gameHandle=h; client.gamePid=DualWindow.ProcessId(h); client.gameSize=b.Size;
                client.windowLabel.Text=DualWindow.Title(h)+$" | {b.Width}×{b.Height}";
                client.status.Text="Pencere seçildi.";
                ApplyAutomaticRoi();
            }
            else
            {
                if(!client.ValidWindow() || !DualWindow.TryBounds(client.gameHandle,out var b) || DualWindow.At(p)!=client.gameHandle)
                { client.status.Text="Fare seçilen oyun penceresinde değil."; return; }
                if(kind==1)
                {
                    client.baitPoints[index]=new Point(p.X-b.X,p.Y-b.Y);
                    client.SaveBaitSettings(); client.RefreshBait();
                    client.status.Text=index==0?"Ana yem kaydedildi.":$"Yedek yem {index} kaydedildi.";
                }
                else
                {
                    var roi=new Rectangle(p.X-50,p.Y-50,100,100);
                    if(!DualWindow.Visible(client.gameHandle,roi))
                    { client.status.Text="Balık alanı görünür ve pencere içinde olmalı."; return; }
                    using var sample=new Bitmap(100,100);
                    using(var g=Graphics.FromImage(sample)) g.CopyFromScreen(roi.Location,Point.Empty,sample.Size);
                    if(!DualWindow.Visible(client.gameHandle,roi)) { client.status.Text="Alan kapandı; tekrar seç."; return; }
                    client.fishOrigin=new Point(roi.X-b.X,roi.Y-b.Y); client.manualRoi=true;
                    client.SaveRoi(); client.SetPreview(new Bitmap(sample)); client.UpdateRoiLabel();
                    client.status.Text="Balık alanı kaydedildi.";
                    ApplyAutomaticRoi();
                }
            }
        }
        catch(Exception ex) { if(!closing) client.status.Text="HATA: "+ex.Message; }
        finally
        {
            busy=false;
            if(!closing&&!IsDisposed)
            {
                WindowState=previous==FormWindowState.Minimized?FormWindowState.Normal:previous;
                Activate(); hint.Text="1. Pencereleri seç  •  2. Yemleri seç  •  3. Başlat"; RefreshControls();
            }
        }
    }
    private void ApplyAutomaticRoi()
    {
        if(second.manualRoi) return;
        second.fishOrigin=first.gameHandle!=IntPtr.Zero && first.gameSize==second.gameSize
            ?first.fishOrigin:new Point(355,183);
        second.UpdateRoiLabel();
    }
    private async Task StartAllAsync()
    {
        if(!CanConfigure) return;
        ApplyAutomaticRoi();
        var clients=useSecond.Checked?new[]{first,second}:new[]{first};
        foreach(var c in clients)
        {
            string? error=c.SetupError();
            if(error!=null) { c.status.Text=error; MessageBox.Show(this,$"CLIENT {c.clientNo}: {error}"); return; }
        }
        if(clients.Length==2 && first.gameHandle==second.gameHandle)
        { MessageBox.Show(this,"İki farklı oyun penceresi seç."); return; }
        busy=true; selectionCancelled=false; RefreshControls(); bool success=false;
        try
        {
            WindowState=FormWindowState.Minimized;
            await Task.Delay(500);
            if(selectionCancelled||closing||licenseBlocked||DualWindow.Emergency) return;
            foreach(var c in clients)
            {
                if(!c.ValidWindow() || !DualWindow.TryBounds(c.gameHandle,out var b) ||
                   !DualWindow.Visible(c.gameHandle,new Rectangle(b.X+c.fishOrigin.X,b.Y+c.fishOrigin.Y,100,100)))
                { c.status.Text="Balık alanı kapalı. Oyunları yan yana aç."; return; }
                foreach(var p in c.baitPoints.Where(p=>p.HasValue))
                {
                    var screenPoint=new Point(b.X+p!.Value.X,b.Y+p.Value.Y);
                    if(!b.Contains(screenPoint)||DualWindow.At(screenPoint)!=c.gameHandle)
                    { c.status.Text="Yem alanı kapalı veya yanlış konumda."; return; }
                }
            }
            foreach(var c in clients) if(!c.Start()) return;
            success=true;
        }
        catch(Exception ex) { hint.Text="HATA: "+ex.Message; }
        finally
        {
            busy=false;
            if(!success)
            {
                first.Stop(); second.Stop();
                if(!closing&&!IsDisposed) { WindowState=FormWindowState.Normal; Activate(); }
            }
            RefreshControls();
        }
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
        if(licenseBlocked) return;
        licenseBlocked=true;
        licenseTimer.Stop(); licenseDisplayTimer.Stop(); StopAll();
        licenseLabel.Text=message;
        first.status.Text="Lisans geçersiz"; second.status.Text="Lisans geçersiz";
        if(!closing&&!IsDisposed) MessageBox.Show(this,"Lisansınız geçerli değil veya kullanım süresi dolmuş.","Lisans Kontrolü",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    private sealed class ClientState
    {
        private readonly MainForm owner;
        public readonly int clientNo;
        public IntPtr gameHandle;
        public uint gamePid;
        public Size gameSize;
        public Point fishOrigin=new(355,183);
        public bool manualRoi;
        public readonly Point?[] baitPoints=new Point?[5];
        private readonly string settingsPath,roiPath;
        public CancellationTokenSource? cancellation;
        private readonly List<Mat> templates=new();
        private int currentBaitIndex;
        private int[] baitUseCounts=new int[5];
        public readonly Label status=MakeLabel("Hazır — pencere seç",52);
        public readonly Label windowLabel=MakeLabel("Pencere seçilmedi",40);
        private readonly Label baitCounterLabel=MakeLabel("Yem kullanımı: 0 / 200",30);
        private readonly Label baitLabel=MakeLabel("Ana yem: seçilmedi",30);
        private readonly Label roiLabel=MakeLabel("Balık alanı: otomatik",30);
        private readonly Label advancedRoiLabel=MakeLabel("Balık alanı: otomatik",30);
        private readonly NumericUpDown timeout=new() { Minimum=10,Maximum=180,Value=45,Width=80 };
        private readonly NumericUpDown threshold=new() { Minimum=10,Maximum=98,Value=20,Width=80 };
        private readonly Button pickWindow=MakeButton("1. PENCERE SEÇ",Blue);
        private readonly Button[] chooseBaitButtons=Enumerable.Range(0,5).Select(i=>MakeButton(i==0?"2. ANA YEM SEÇ":$"Yedek yem {i} seç",Blue)).ToArray();
        private readonly Button[] clearBaitButtons=Enumerable.Range(0,4).Select(_=>MakeButton("Sil",Blue)).ToArray();
        private readonly Button pickFish=MakeButton("Balık alanını elle seç",Blue);
        private readonly Button autoFish=MakeButton("Otomatik alana dön",Blue);
        private readonly PictureBox preview=new() { Width=100,Height=100,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black };
        public ClientState(MainForm owner,int no)
        {
            this.owner=owner; clientNo=no;
            settingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Metin2BalikBot",$"dual-v1-client-{no}-bait.json");
            roiPath=settingsPath+".v2.roi";
            try
            {
                if(File.Exists(settingsPath))
                {
                    var data=System.Text.Json.JsonSerializer.Deserialize<int[]?[]>(File.ReadAllText(settingsPath));
                    if(data?.Length==5) for(int i=0;i<5;i++)
                        if(data[i] is { Length: >=2 } xy) baitPoints[i]=new Point(xy[0],xy[1]);
                }
                // Preserve the first client's previously calibrated area. Client 2 defaults to shared geometry.
                string source=File.Exists(roiPath)?roiPath:no==1?settingsPath+".roi":"";
                if(File.Exists(source))
                {
                    var xy=File.ReadAllText(source).Split(',');
                    if(xy.Length==2&&int.TryParse(xy[0],out int x)&&int.TryParse(xy[1],out int y))
                    { fishOrigin=new Point(x,y); manualRoi=true; }
                }
            }
            catch(Exception ex) { status.Text="Ayar okunamadı: "+ex.Message; }
            pickWindow.Click+=async (_,_)=>await owner.SelectAsync(this,0);
            for(int i=0;i<5;i++)
            {
                int index=i;
                chooseBaitButtons[i].Click+=async (_,_)=>await owner.SelectAsync(this,1,index);
                if(i>0) clearBaitButtons[i-1].Click+=(_,_)=>{
                    if(!owner.CanConfigure) return;
                    try { baitPoints[index]=null; SaveBaitSettings(); RefreshBait(); }
                    catch(Exception ex) { status.Text=ex.Message; }
                };
            }
            pickFish.Click+=async (_,_)=>await owner.SelectAsync(this,2);
            autoFish.Click+=(_,_)=>{
                if(!owner.CanConfigure) return;
                try
                {
                    // Explicit reset marker prevents importing legacy ROI again on restart.
                    Directory.CreateDirectory(Path.GetDirectoryName(roiPath)!);
                    File.WriteAllText(roiPath,"auto");
                    manualRoi=false; fishOrigin=new Point(355,183); SetPreview(null);
                    owner.ApplyAutomaticRoi(); UpdateRoiLabel();
                }
                catch(Exception ex) { status.Text=ex.Message; }
            };
            RefreshBait(); UpdateRoiLabel();
        }
        public Control BuildCard(bool advanced)
        {
            var card=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,BackColor=PanelColor,Padding=new Padding(12),Margin=new Padding(6) };
            var heading=MakeLabel($"CLIENT {clientNo}",34); heading.Font=new Font("Segoe UI",15,FontStyle.Bold); heading.ForeColor=Color.DeepSkyBlue;
            card.Controls.Add(heading);
            if(!advanced)
            {
                card.Controls.Add(pickWindow); card.Controls.Add(windowLabel);
                card.Controls.Add(chooseBaitButtons[0]); card.Controls.Add(baitLabel);
                card.Controls.Add(roiLabel); card.Controls.Add(baitCounterLabel); card.Controls.Add(status);
                status.ForeColor=Color.LightGreen;
            }
            else
            {
                card.Controls.Add(MakeLabel("Yedek yemler"));
                for(int i=1;i<5;i++)
                {
                    var row=new FlowLayoutPanel { Width=300,Height=43,WrapContents=false };
                    clearBaitButtons[i-1].Width=58;
                    row.Controls.Add(chooseBaitButtons[i]); row.Controls.Add(clearBaitButtons[i-1]); card.Controls.Add(row);
                }
                card.Controls.Add(MakeLabel("Hassasiyet (%)")); card.Controls.Add(threshold);
                card.Controls.Add(MakeLabel("Balık bekleme süresi (sn)")); card.Controls.Add(timeout);
                card.Controls.Add(advancedRoiLabel); card.Controls.Add(pickFish); card.Controls.Add(autoFish); card.Controls.Add(preview);
            }
            return card;
        }
        public void SetControls(bool enabled)
        {
            pickWindow.Enabled=enabled; pickFish.Enabled=enabled; autoFish.Enabled=enabled;
            threshold.Enabled=enabled; timeout.Enabled=enabled;
            foreach(var b in chooseBaitButtons) b.Enabled=enabled;
            for(int i=0;i<4;i++) clearBaitButtons[i].Enabled=enabled&&baitPoints[i+1].HasValue;
        }
        public void RefreshBait()
        {
            baitLabel.Text=$"Ana yem: {(baitPoints[0].HasValue?"seçildi":"seçilmedi")} | Yedek: {baitPoints.Skip(1).Count(p=>p.HasValue)}/4";
            for(int i=0;i<5;i++) chooseBaitButtons[i].Text=(i==0?"2. ANA YEM SEÇ":$"Yedek yem {i} seç")+(baitPoints[i].HasValue?" ✓":"");
        }
        public void UpdateRoiLabel()
        {
            roiLabel.Text=manualRoi?"Balık alanı: kayıtlı":"Balık alanı: otomatik";
            advancedRoiLabel.Text=$"{roiLabel.Text} ({fishOrigin.X}, {fishOrigin.Y})";
        }
        public void SaveBaitSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath,System.Text.Json.JsonSerializer.Serialize(baitPoints.Select(p=>p.HasValue?new[]{p.Value.X,p.Value.Y}:null).ToArray()));
        }
        public void SaveRoi()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(roiPath)!);
            File.WriteAllText(roiPath,$"{fishOrigin.X},{fishOrigin.Y}");
        }
        public void SetPreview(Image? image) { var old=preview.Image; preview.Image=image; old?.Dispose(); }
        public void DisposePreview()=>SetPreview(null);
        public bool ValidWindow()=>DualWindow.TryBounds(gameHandle,out var b)&&b.Size==gameSize&&DualWindow.ProcessId(gameHandle)==gamePid;
        public string? SetupError()
        {
            if(!ValidWindow()) return "Oyun penceresini seç.";
            if(!baitPoints.Any(p=>p.HasValue)) return "En az bir yem seç.";
            if(!new Rectangle(0,0,gameSize.Width,gameSize.Height).Contains(new Rectangle(fishOrigin.X,fishOrigin.Y,100,100)))
                return "Gelişmiş ayarlardan balık alanını seç.";
            return null;
        }
        private void Post(Action action)
        {
            if(owner.closing||owner.IsDisposed||!owner.IsHandleCreated) return;
            try { owner.BeginInvoke(new Action(()=>{if(!owner.closing&&!owner.IsDisposed) action();})); }
            catch(InvalidOperationException) { }
        }
        public bool Start()
        {
            if(cancellation!=null || owner.licenseBlocked || !DualWindow.Claim(gameHandle)) { status.Text="Pencere zaten kullanılıyor."; return false; }
            try
            {
                foreach(var image in templates) image.Dispose();
                templates.Clear();
                for(int i=1;i<=6;i++)
                {
                    var image=Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,$"balik{i}.png"),ImreadModes.Color);
                    if(image.Empty()) { image.Dispose(); throw new IOException($"Balık şablonu {i} okunamadı."); }
                    templates.Add(image);
                }
                int waitSeconds=(int)timeout.Value; double minScore=(double)threshold.Value/100;
                currentBaitIndex=Array.FindIndex(baitPoints,p=>p.HasValue); baitUseCounts=new int[5];
                var cts=new CancellationTokenSource(); cancellation=cts;
                status.Text="BOT ÇALIŞIYOR"; _=Task.Run(()=>BotLoop(cts,waitSeconds,minScore)); return true;
            }
            catch(Exception ex)
            {
                DualWindow.Release(gameHandle);
                foreach(var image in templates) image.Dispose(); templates.Clear();
                status.Text="HATA: "+ex.Message; return false;
            }
        }
        public void Stop() { if(cancellation!=null) { cancellation.Cancel(); status.Text="Durduruluyor..."; } }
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
Post(()=>status.Text=$"Balik bekleniyor | Skor: {bestScore*100:F1}%");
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
            if(!owner.licenseBlocked) status.Text=final;
            owner.RefreshControls();
        });
    }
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

    public static void ClickCaption(Point p,IntPtr expected,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(DualWindow.Emergency) throw new OperationCanceledException();
        if(Cursor.Position!=p || !DualWindow.CaptionAt(expected,p))
            throw new InvalidOperationException("Baslik cubugu degisti; tiklama iptal edildi.");
        var down=new INPUT { type=INPUT_MOUSE,U=new InputUnion { mi=new MOUSEINPUT { dwFlags=0x0002 } } };
        var up=new INPUT { type=INPUT_MOUSE,U=new InputUnion { mi=new MOUSEINPUT { dwFlags=0x0004 } } };
        if(SendInput(2,new[]{down,up},Marshal.SizeOf<INPUT>())!=2)
        {
            SendInput(1,new[]{up},Marshal.SizeOf<INPUT>());
            throw new InvalidOperationException("Pencere etkinlestirme tiklamasi basarisiz.");
        }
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
