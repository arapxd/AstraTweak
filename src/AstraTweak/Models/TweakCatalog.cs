using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using AstraTweak.Services;

namespace AstraTweak.Models;

public sealed class TweakGroup : INotifyPropertyChanged
{
    public TweakGroup(string name, string iconKey, IEnumerable<TweakItem> items)
    {
        Name = name;
        Icon = (Geometry)Application.Current.FindResource(iconKey);
        Items = new ObservableCollection<TweakItem>(items);
        foreach (var item in Items)
        {
            item.PropertyChanged += (_, _) => Refresh();
        }

        Refresh();
    }

    public string Name { get; }
    public Geometry Icon { get; }
    public ObservableCollection<TweakItem> Items { get; }

    public string CountText { get; private set; } = "";
    public string StateText { get; private set; } = "";

    private void Refresh()
    {
        var selected = Items.Count(i => i.IsSelected);
        CountText = $"{selected}/{Items.Count}";
        StateText = Loc.T(selected == 0 ? "Hiçbiri" : selected == Items.Count ? "Hepsi" : "Kısmi");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CountText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StateText)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class TweakCatalog
{
    public static List<TweakGroup> Build()
    {
        var settings = ((App)Application.Current).Settings;
        var saved = settings.SelectedTweaks;
        var useSaved = saved.Count > 0;

        TweakItem Item(string id, string title, string desc, string risk = "low", bool rec = false, bool restart = false, string support = "all") =>
            new()
            {
                Id = id,
                Title = Loc.T(title),
                Desc = Loc.T(desc),
                Risk = risk,
                Recommended = rec,
                NeedsRestart = restart,
                Support = support,
                IsSelected = !useSaved || saved.Contains(id)
            };

        var game = new TweakGroup(Loc.T("Oyun"), "IcoGamepad",
        [
            Item("game-mode", "Oyun Modu", "Windows oyun zamanlayıcısını ve oyun modu davranışını optimize eder.", rec: true),
            Item("gpu-sched", "GPU Zamanlama", "Donanım hızlandırmalı GPU zamanlamasını açar (HAGS).", rec: true, restart: true),
            Item("low-latency", "Düşük Gecikme", "Ağ/giriş gecikmesini etkileyen temel ayarları düzenler.", rec: true),
            Item("fullscreen-opt", "Tam Ekran Optimizasyonları", "Oyunlarda tam ekran optimizasyonu/FSE davranışını düzenler.", rec: true),
            Item("timer-05", "0.5ms Timer Resolution", "Windows zamanlayıcısını 0.5 ms çözünürlüğe ayarlar.", "med"),
            Item("msi-mode", "GPU & Ağ MSI Modu", "Donanıma özgü MSI modu için bilgi/not; otomatik zorlanmaz.", "high", restart: true),
            Item("game-bar", "Oyun Çubuğu ve Kayıt", "Arka plan oyun kaydı ve Game Bar yakalamayı kapatır.", rec: true),
            Item("core-park", "Çekirdek Parkı", "CPU çekirdek parkını azaltacak güç ayarını uygular.", "med")
        ]);

        var system = new TweakGroup(Loc.T("Sistem"), "IcoCpu",
        [
            Item("power-plan", "Tam Güç Planı", "Aktif planın ayarlarıyla \"Astra Performance\" planını oluşturur ve etkinleştirir.", rec: true),
            Item("memory-mgmt", "Bellek Yönetimi", "Bellek yönetimi ayarlarını oyun odaklı düzenler.", "med"),
            Item("background-svc", "Arka Plan Servisleri", "Telemetri servislerini (DiagTrack vb.) kısıtlar.", "med"),
            Item("visual-fx", "Görsel Efektler", "Animasyonları azaltıp arayüz yanıtını hızlandırır."),
            Item("menu-delay", "Menü Gecikmesini Kaldır", "Menü açılış gecikmesini azaltır (daha hızlı hissiyat).", rec: true),
            Item("startup-delay", "Başlangıç Gecikmesini Kapat", "Uygulamaların başlangıç gecikmesini kaldırır.", rec: true),
            Item("sysmain", "SysMain ve Arama", "SysMain ve Windows Search başlangıç türünü düzenler.", "med"),
            Item("hibernate-off", "Hazırda Bekletmeyi Kapat", "Hibernation'ı kapatır; disk alanı kazanır ve uyku davranışını sadeleştirir.", "med"),
            Item("usb-power", "USB Güç Tasarrufunu Kapat", "USB seçici askıya almayı kapatır (giriş/USB cihazlar için).", rec: true),
            Item("sticky-keys", "Yapışkan Tuşları Kapat", "Sticky/Toggle/Filter Keys kısayol tetiklerini kapatır.", rec: true),
            Item("mouse-accel", "Fare İvmesini Kapat", "Windows mouse acceleration (Enhance Pointer Precision) kapatır.", rec: true),
            Item("disable-last-access", "Son Erişim Tarihini Kapat", "Disk dosya erişim zamanı güncellemesini kapatır; disk yükünü azaltır.", rec: true),
            Item("prefetch-off", "Prefetch/Superfetch Kapat", "Prefetch ve Superfetch (SysMain) ön yüklemeyi kapatır (SSD'lerde önerilir).", "med"),
            Item("power-throttling-off", "Güç Kısıtlamasını Kapat (Power Throttling)", "Arka plan işlemlerde CPU kısıtlamasını kapatır.", "med"),
            Item("edge-startup-boost", "Edge Başlangıç Hızlandırmayı Kapat", "Edge'nin arka planda açık kalmasını ve hızlı başlamasını engeller.", "med", rec: true),
            Item("wifi-power", "Wi-Fi Güç Tasarrufunu Kapat", "Kablosuz adaptör güç tasarrufunu kapatır (en yüksek performans).", rec: true),
            Item("ahci-lpm", "AHCI Bağlantı Güç Yönetimini Kapat", "SATA AHCI bağlantı güç yönetimini (LPM) devre dışı bırakır.", "med"),
            Item("pcie-power", "PCIe Güç Yönetimini Kapat", "PCI Express bağlantı durumu güç yönetimini kapatır (GPU/NVMe gecikmesini azaltır).", "med"),
            Item("no-sleep", "Uyku ve Ekran Kapanmasını Kapat", "Ekran kapanma ve uyku zaman aşımını kapatır (oyun/indirme için).", "med"),
            Item("disk-write-cache", "Disk Yazma Önbelleğini Aç", "Fiziksel disklerde yazma önbelleğini açar (donanıma bağlı).", "med")
        ]);

        var network = new TweakGroup(Loc.T("Ağ"), "IcoGlobe",
        [
            Item("dns-cache", "DNS Önbelleğini Temizle", "DNS önbelleğini temizler."),
            Item("net-throttle", "Ağ Kısıtlamasını Kaldır", "Network throttling/system responsiveness kısıtlarını gevşetir.", rec: true),
            Item("nagle", "Nagle Algoritmasını Kapat", "Küçük paket gecikmesini azaltmak için Nagle'ı kapatır.", "med"),
            Item("qos", "QoS ve Oyun Trafiği", "QoS/oyun önceliği ayarlarını düzenler.", "med"),
            Item("adapter-power", "Adaptör Güç Tasarrufu", "Ağ adaptörü güç tasarrufunu kapatır.", "med"),
            Item("adapter-buffer", "Adaptör Arabellekleri", "Donanıma özgü; bu sürümde otomatik değiştirilmez.", "high")
        ]);

        var extra = new TweakGroup(Loc.T("Gelişmiş"), "IcoSparkles",
        [
            Item("telemetry", "Telemetriyi Kısıtla", "Windows telemetri politikası ve DiagTrack servisini kısıtlar.", "med"),
            Item("clipboard-sync", "Pano Geçmişini Kapat", "Bulut/yerel pano geçmişi özelliğini kapatır."),
            Item("activity-history", "Etkinlik Geçmişini Kapat", "Etkinlik geçmişi yayınlama/yüklemeyi kapatır.", rec: true),
            Item("background-apps", "Arka Plan Uygulamaları", "Uygulamaların arka planda çalışmasını kısıtlar.", "med", rec: true),
            Item("delivery-opt", "Delivery Optimization Kısıtla", "Windows güncelleme paylaşım/indirme modunu kısıtlar.", "med"),
            Item("location", "Konum Servisini Kapat", "Konum servis politikasını kapatır.", "med", rec: true),
            Item("nvidia-preference", "İşlemci Boost Tercihi", "Güç planında işlemci boost modunu performans odaklı ayarlar.", "med"),
            Item("windows-update", "Windows Update Hizmetlerini Kısıtla", "Update/medic/delivery servislerini manuel moda çeker (otomatik sürpriz indirme azalır).", "med"),
            Item("feedback-tasks", "Geri Bildirim Görevlerini Kapat", "CEIP/ProgramDataUpdater zamanlanmış görevlerini kapatır."),
            Item("cloud-sync", "Bulut Senkronizasyonu Kapat", "Windows ayar senkronizasyonunu kapatır."),
            Item("search-cloud", "Bulut Aramayı Kapat", "Arama kutusu bulut/Bing önerilerini kapatır."),
            Item("silent-apps", "Sessiz Uygulama Yüklemeyi Kapat", "Windows'un sessiz öneri/uygulama kurmasını kapatır."),
            Item("sqm-ceip", "SQM/CEIP Kapat", "Müşteri deneyimi iyileştirme telemetrisini kapatır.", "med"),
            Item("show-file-ext", "Dosya Uzantılarını Göster", "Gezgin'de dosya uzantılarını görünür yapar.") ,
            Item("consumer-features", "Tüketici Özelliklerini Kapat", "Önerilen uygulama/reklam önerilerini azaltır.", rec: true),
            Item("windows-tips", "Windows İpuçlarını Kapat", "Windows ipuçları ve öneri bildirimlerini kapatır."),
            Item("copilot-disable", "Copilot'u Kapat", "Windows Copilot'u devre dışı bırakır (varsa).", "med", support: "win11"),
            Item("classic-context-menu", "Klasik Sağ Tık Menüsü", "Windows 11'de klasik sağ tık menüsünü açar.", restart: true, support: "win11"),
            Item("fast-startup-off", "Hızlı Başlatmayı Kapat", "Fast Startup'ı kapatır; çift önyükleme/driver sorunlarını azaltabilir.", "med"),
            Item("disable-cortana", "Cortana'yı Kapat", "Cortana ve web arama entegrasyonunu kapatır.", "med", rec: true),
            Item("disable-smart-screen", "SmartScreen'i Kapat", "SmartScreen filtrelemesini kapatır (daha az uyarı, daha az koruma).", "high"),
            Item("disable-ink", "Windows Ink'i Kapat", "Windows Ink çalışma alanı özelliklerini kapatır.", rec: true),
            Item("disable-spell", "Yazım/Otomatik Düzeltmeyi Kapat", "Dokunmatik klavye yazım denetimi ve otomatik düzeltmeyi kapatır.", rec: true),
            Item("disable-start-ads", "Başlat Öneri/Reklamlarını Kapat", "Başlat menüsü önerilerini ve bazı öneri bildirimlerini kapatır."),
            Item("disable-error-reporting", "Hata Raporlamayı Kapat", "Windows Error Reporting servisini kapatır.", "med"),
            Item("disable-compat-assistant", "Uyumluluk Yardımcısını Kapat", "Program Compatibility Assistant servisini kapatır.", "med", rec: true),
            Item("disable-sensor-services", "Sensör Servislerini Kapat", "Sensör servislerini kapatır (dokunmatik/tablet değilse genelde gereksiz).", "med"),
            Item("advertising-id", "Reklam Kimliğini Kapat", "Uygulamaların reklam kimliği kullanımını kapatır."),
            Item("app-launch-tracking", "Uygulama Başlatma Takibini Kapat", "Başlat menüsünün uygulama kullanımını izlemesini kapatır."),
            Item("recent-docs", "Son Belgeleri Kapat", "Başlat menüsünde son kullanılan belgeleri kapatır."),
            Item("autoplay-off", "Otomatik Oynatmayı Kapat", "Takılan aygıtların otomatik açılmasını engeller.", rec: true),
            Item("ps7-telemetry", "PowerShell / .NET Telemetrisini Kapat", "PowerShell ve .NET CLI kullanım telemetrisini kapatır."),
            Item("remote-assistance", "Uzak Yardımı Kapat", "Windows Uzak Yardım ile bağlantı izinlerini kapatır.", "med"),

            // Win11 / privacy additions
            Item("recall-off", "Recall'u Kapat (AI Veri Analizi)", "Windows Recall'un ekran/veri analizini kapatır (Win11 24H2+).", "med", support: "win11"),
            Item("start-recommendations", "Başlat Öneri Bildirimlerini Kapat", "Windows 11 başlangıç menüsü öneri bildirimlerini kapatır.", support: "win11"),
            Item("win11-windowed-games", "Pencere İçi Oyun İyileştirmeleri", "Pencere içi oyunlar için pencere iyileştirmelerini açar (Win11).", support: "win11"),
            Item("input-personalization-off", "Konuşma/Mürekkep/Klavye Kişiselleştirmesini Kapat", "Konuşma tanıma, mürekkep ve klavye kişiselleştirme veri toplamayı kapatır.", "med")
        ]);


        var ui = new TweakGroup(Loc.T("Görünüm & Arayüz"), "IcoLayout",
        [
            Item("disable-shortcut-suffix", "Kısayol Sonekini Kaldır", "Yeni kısayollarda '- Kısayol' son ekini kaldırır."),
            Item("disable-lock-screen", "Kilit Ekranını Kapat", "Windows kilit ekranını atlar.", "med"),
            Item("disable-action-center", "Bildirim Merkezini Kapat", "Eylem/Bildirim merkezini kapatır.", "med"),
            Item("disable-transparency", "Saydamlığı Kapat", "Şeffaflık efektlerini kapatır; performansı biraz artırabilir."),
            Item("show-all-tray-icons", "Tüm Tepsi Simgelerini Göster", "Görev çubuğundaki tüm simgeleri gösterir."),
            Item("disable-shake", "Aero Shake'i Kapat", "Pencere sallayınca küçültme özelliğini kapatır."),
            Item("disable-snap-assist", "Snap Assist'i Kapat", "Pencere yapıştırma yardımını kapatır."),
            Item("disable-widgets", "Widget'ları Kapat", "Windows 11 widget özelliğini kapatır.", support: "win11"),
            Item("disable-chat", "Sohbet Simgesini Kapat", "Görev çubuğu sohbet simgesini kapatır.", support: "win11"),
            Item("disable-storage-sense", "Storage Sense'i Kapat", "Otomatik depolama temizliğini kapatır."),
            Item("verbose-logon", "Ayrıntılı Giriş/Çıkış Mesajları", "Başlatma/kapatma sırasında ayrıntılı durum mesajları gösterir."),
            Item("compact-explorer", "Kompakt Dosya Gezgini", "Dosya Gezgini'nde sıkışık görünümü açar."),
            Item("wallpaper-quality", "Duvar Kağıdı Kalitesini Artır", "JPEG duvar kağıdı sıkıştırmasını azaltır (%100).")
        ]);


        var risky = new TweakGroup(Loc.T("Gelişmiş (Riskli)"), "IcoShield",
        [
            Item("disable-defender-rt", "Windows Defender Gerçek Zamanlı Korumayı Kapat", "Gerçek zamanlı korumayı kapatır. Güvenliği düşürür; sadece bilerek kullan.", "high"),
            Item("disable-uac", "UAC'yi Kapat", "Kullanıcı Hesabı Denetimi'ni kapatır. Güvenliği ciddi düşürür; yeniden başlatma gerekir.", "high"),
            Item("disable-memory-integrity", "Bellek Bütünlüğünü (HVCI) Kapat", "Çekirdek yalıtımı bellek bütünlüğünü kapatır. Bazı sistemlerde performans artabilir; güvenlik azalır.", "high"),
            Item("disable-core-isolation", "Çekirdek Yalıtımını (VBS) Kapat", "VBS/çekirdek yalıtımını kapatır. Güvenlik azalır; yeniden başlatma gerekir.", "high"),
            Item("disable-mitigations", "CPU Zafiyet Azaltmalarını Kapat", "Spectre/Meltdown vb. azaltmaları kapatır. Performans artırabilir ama güvenlik riski yüksektir.", "high"),
            Item("disable-mpo", "MPO'yu Kapat (Multiplane Overlay)", "Ekran takılması/flicker sorunu yaşayanlar için MPO'yu kapatır. Yeniden başlatma gerekebilir.", "med"),
            Item("disable-tdr", "GPU TDR'yi Kapat", "Ekran sürücüsü zaman aşımı algılamasını kapatır. Donma teşhisinde kullanılır; risklidir.", "high"),
            Item("msi-mode-gpu", "GPU/Ağ için MSI Mode Aç", "Destekleyen GPU ve ağ aygıtlarında Message Signaled Interrupts açar. Donanıma bağlıdır.", "high")
        ]);

        return [game, system, network, ui, extra, risky];
    }
}
