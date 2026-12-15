using System.ComponentModel;
using AstraTweak.Services;

namespace AstraTweak.Models;

public sealed class ServiceGroup
{
    public required string Name { get; init; }
    public required string Key { get; init; }
    public List<ServiceItem> Items { get; set; } = [];
}

public sealed class ServiceItem : INotifyPropertyChanged
{
    private bool _enabled;
    private bool _running;

    public required string Id { get; init; }          // service name
    public required string Title { get; init; }
    public required string Desc { get; init; }
    public required string Note { get; init; }        // plain "what it does"
    public required string Group { get; init; }
    public bool RecommendedDisable { get; init; }
    public string Importance { get; init; } = "optional"; // safe/optional/caution

    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled == value) return; _enabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText))); }
    }

    public bool Running
    {
        get => _running;
        set { if (_running == value) return; _running = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Running))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText))); }
    }

    public string StatusText => !Enabled ? Loc.T("Kapalı") : (Running ? Loc.T("Çalışıyor") : Loc.T("Etkin (durmuş)"));

    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class ServicesCatalog
{
    public static List<ServiceGroup> Build()
    {
        ServiceItem S(string id, string title, string desc, string note, string group, string importance, bool rec = true) =>
            new() { Id = id, Title = title, Desc = Loc.T(desc), Note = Loc.T(note), Group = group, Importance = importance, RecommendedDisable = rec, Enabled = WindowsServiceManager.IsEnabled(id), Running = WindowsServiceManager.IsRunning(id) };

        var items = new List<ServiceItem>
        {
            S("DiagTrack", "Connected User Experiences (DiagTrack)", "Telemetri ve kullanım verisi toplar.", "Microsoft'a tanılama/veri gönderir. Günlük kullanım için gerekli değil.", "user", "safe"),
            S("dmwappushservice", "WAP Push Message Routing", "Telemetri push iletimi.", "Tanılama mesajlarını iletir. Kapatılması genelde sorun çıkarmaz.", "user", "safe"),
            S("RetailDemo", "Retail Demo", "Mağaza demo modu servisi.", "Sadece mağaza demo modu içindir. Normal PC'de gereksiz.", "user", "safe"),
            S("XblAuthManager", "Xbox Live Auth Manager", "Xbox Live kimlik doğrulama.", "Xbox oyunları/uygulamaları kullanmıyorsan kapatılabilir.", "user", "optional"),
            S("XblGameSave", "Xbox Live Game Save", "Xbox bulut kayıt servisi.", "Xbox bulut kayıt kullanmıyorsan kapatılabilir.", "user", "optional"),
            S("XboxNetApiSvc", "Xbox Networking", "Xbox ağ servisi.", "Xbox ağ özellikleri gerekmiyorsa kapatılabilir.", "user", "optional"),
            S("XboxGipSvc", "Xbox Accessory Management", "Xbox aksesuar servisi.", "Xbox aksesuarı yoksa kapatılabilir.", "user", "optional"),

            S("MapsBroker", "Downloaded Maps Manager", "Çevrimdışı harita servisi.", "Windows Haritalar'ı kullanmıyorsan gereksiz.", "platform", "safe"),
            S("lfsvc", "Geolocation", "Konum servisi.", "Konum kullanan uygulamaların yoksa kapatılabilir.", "platform", "optional"),
            S("PhoneSvc", "Phone Service", "Telefon bağlantı servisi.", "Telefon eşleştirme kullanmıyorsan gereksiz.", "platform", "safe"),
            S("WalletService", "Wallet Service", "Cüzdan servisi.", "Windows Wallet kullanılmıyorsa gereksiz.", "platform", "safe"),

            S("WSearch", "Windows Search", "Dosya indeksleme servisi.", "Arama hızlanır ama diskte çalışır. SSD'de kapatmak performans kazandırabilir; arama yavaşlar.", "comm", "optional"),
            S("SysMain", "SysMain (Superfetch)", "Uygulama ön yükleme.", "Sık kullanılanları RAM'e alır. Oyunlarda/SSD'de kapatmak bazen daha iyi olur.", "comm", "optional"),
            S("wisvc", "Windows Insider Service", "Insider program servisi.", "Insider programında değilsen gereksiz.", "comm", "safe"),

            S("WwanSvc", "WWAN AutoConfig", "Mobil geniş bant servisi.", "SIM/mobil internet kullanmıyorsan kapatılabilir.", "connect", "safe"),
            S("icssvc", "Mobile Hotspot", "Mobil etkin nokta servisi.", "Hotspot paylaşmıyorsan gereksiz.", "connect", "safe"),
            S("RemoteAccess", "Routing and Remote Access", "Yönlendirme/uzak erişim.", "VPN/yonlendirme sunucusu değilsen kapalı kalabilir.", "connect", "caution"),

            S("Spooler", "Print Spooler", "Yazdırma kuyruğu.", "Yazıcı kullanmıyorsan kapatılabilir. Yazıcı olunca tekrar aç.", "local", "optional"),
            S("FDResPub", "Function Discovery Resource Publication", "Ağ cihaz keşfi yayını.", "Ağda cihaz paylaşımı/keşfi gerekmiyorsa kapatılabilir.", "local", "optional"),
            S("fdPHost", "Function Discovery Provider Host", "Ağ cihaz keşfi.", "Ağ keşfi kullanmıyorsan kapatılabilir.", "local", "optional"),

            S("RemoteRegistry", "Remote Registry", "Uzaktan kayıt defteri erişimi.", "Güvenlik için kapalı kalması önerilir.", "remote", "safe"),
            S("TermService", "Remote Desktop Services", "Uzak masaüstü servisi.", "Uzak masaüstü kullanmıyorsan kapatılabilir.", "remote", "caution"),
            S("SessionEnv", "Remote Desktop Configuration", "Uzak masaüstü yapılandırması.", "Uzak masaüstü kapalıysa gereksiz.", "remote", "optional"),

            S("Fax", "Fax", "Faks servisi.", "Faks kullanılmıyorsa tamamen gereksiz.", "hardware", "safe"),
            S("TapiSrv", "Telephony", "Telefon/API servisi.", "Eski telefon/faks yazılımları yoksa gereksiz.", "hardware", "optional"),
            S("AssignedAccessManagerSvc", "Assigned Access Manager", "Kiosk atanmış erişim.", "Kiosk modu kullanılmıyorsa gereksiz.", "hardware", "safe"),

            S("PrintNotify", "Printer Extensions and Notifications", "Yazıcı bildirimleri.", "Yazıcı yoksa gereksiz.", "print", "safe"),
            S("WerSvc", "Windows Error Reporting", "Hata raporlama servisi.", "Çökmeleri Microsoft'a raporlar. Kapatmak sorunu çözmez, sadece raporu keser.", "print", "optional"),

            S("PcaSvc", "Program Compatibility Assistant", "Uyumluluk yardımcısı.", "Eski program uyumluluk uyarıları için. Kapatmak küçük bir hız kazandırabilir.", "diag", "optional"),
            S("diagsvc", "Diagnostic Execution Service", "Tanılama çalıştırma.", "Windows tanılama araçları için gerekir. Sorun giderme kullanıyorsan açık kalsın.", "diag", "caution"),
            S("WdiServiceHost", "Diagnostic Service Host", "Tanılama ana bilgisayarı.", "Tanılama araçları için kullanılır.", "diag", "caution"),
            S("WdiSystemHost", "Diagnostic System Host", "Tanılama sistem ana bilgisayarı.", "Sistem tanılaması için kullanılır.", "diag", "caution"),
        };

        var groups = new List<ServiceGroup>
        {
            new() { Name = Loc.T("Kullanıcı Özellikleri"), Key = "user" },
            new() { Name = Loc.T("Platform ve Cihazlar"), Key = "platform" },
            new() { Name = Loc.T("İletişim ve Veri"), Key = "comm" },
            new() { Name = Loc.T("Bağlantı"), Key = "connect" },
            new() { Name = Loc.T("Yerel ve Keşif"), Key = "local" },
            new() { Name = Loc.T("Uzak ve Paylaşım"), Key = "remote" },
            new() { Name = Loc.T("Donanım ve Görüntü"), Key = "hardware" },
            new() { Name = Loc.T("Yazdırma ve Diğer"), Key = "print" },
            new() { Name = Loc.T("Tanılama ve Bakım"), Key = "diag" },
        };

        foreach (var g in groups)
            g.Items = items.Where(i => i.Group == g.Key).ToList();
        return groups;
    }
}
