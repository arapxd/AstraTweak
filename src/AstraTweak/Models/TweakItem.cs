using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using AstraTweak.Services;

namespace AstraTweak.Models;

public sealed class TweakItem : INotifyPropertyChanged
{
    private bool _isOn;
    private bool _isBusy;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Desc { get; init; }
    public string Risk { get; init; } = "low";

    public Brush RiskBrush => Risk switch
    {
        "high" => (Brush)Application.Current.FindResource("RedDot"),
        "med" => (Brush)Application.Current.FindResource("AmberDot"),
        _ => (Brush)Application.Current.FindResource("GreenDot")
    };
    public Visibility Bar2Vis => Risk is "med" or "high" ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Bar3Vis => Risk == "high" ? Visibility.Visible : Visibility.Collapsed;
    public string RiskLabel => Loc.T(Risk switch { "high" => "Yüksek risk", "med" => "Orta risk", _ => "Düşük risk" });

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            _isOn = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOn)));
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value) return;
            _isBusy = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsBusy)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnabled)));
        }
    }

    public bool IsEnabled => !_isBusy;

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class TweakGroup
{
    public required string Name { get; init; }
    public required ObservableCollection<TweakItem> Items { get; init; }
}

public static class TweakCatalog
{
    public static List<TweakGroup> Build()
    {
        TweakItem Item(string id, string title, string desc, string risk = "low") =>
            new() { Id = id, Title = Loc.T(title), Desc = Loc.T(desc), Risk = risk, IsOn = TweakEngine.IsEnabled(id) };

        var game = new TweakGroup
        {
            Name = Loc.T("OYUN VE PERFORMANS"),
            Items = new ObservableCollection<TweakItem>
            {
                Item("bg-game-recording", "Arka plan oyun kaydını kapat", "Game DVR kapanır, oyunda boşa kayıt yapılmaz. Xbox Game Bar ile kayıt (Win+Alt+R) çalışmaz."),
                Item("gpu-sched", "Donanım hızlandırmalı GPU zamanlaması", "Ekran kartının kendi belleğini yönetmesini sağlar, gecikmeyi azaltabilir. Yeniden başlatma gerekir.", "med"),
                Item("mouse-accel", "Fare ivmesini kapat", "\"İşaretçi hassasiyetini artır\" kapanır; fareyi aynı mesafe oynatınca nişan hep aynı yere gider."),
                Item("bg-apps", "Arka plan uygulamalarını kapat", "Store uygulamaları kapalıyken arka planda çalışmaz. WhatsApp gibi Store uygulamaları kapalıyken bildirim göndermez.", "med"),
                Item("sticky-keys", "Yapışkan tuşlar uyarısını kapat", "Oyunda 5 kez Shift'e basınca çıkan ve oyunu alta atan pencere bir daha çıkmaz."),
                Item("power-throttling", "Güç kısıtlamasını kapat", "Windows arka plandaki programların işlemci hızını kısmaz. Dizüstünde pil biraz daha hızlı biter.", "med"),
                Item("fast-startup", "Hızlı başlatmayı kapat", "Kapat-aç yapınca Windows gerçekten sıfırdan açılır; sürücü ve güncelleme sorunlarını azaltır.")
            }
        };

        var privacy = new TweakGroup
        {
            Name = Loc.T("GİZLİLİK"),
            Items = new ObservableCollection<TweakItem>
            {
                Item("telemetry", "Telemetriyi kapat", "Windows'un Microsoft'a kullanım ve tanılama verisi göndermesini en aza indirir.", "med"),
                Item("advertising-id", "Reklam kimliğini kapat", "Uygulamaların sana özel reklam göstermek için kullandığı kimliği kapatır."),
                Item("activity-history", "Etkinlik geçmişini kapat", "Açtığın dosya ve uygulamaların geçmişinin toplanmasını durdurur."),
                Item("recommendations", "Öneri ve reklamları kapat", "Başlat menüsü, ayarlar ve kilit ekranındaki önerileri ve sessizce kurulan uygulamaları kapatır.", "med"),
                Item("copilot", "Copilot'u kapat", "Windows Copilot'u ve görev çubuğundaki Copilot butonunu kapatır.", "med"),
                Item("recall", "Recall'u kapat (Windows 11)", "Ekranın düzenli aralıklarla görüntüsünü alıp kaydeden Recall özelliğini kapatır.", "med"),
                Item("search-web", "Başlat menüsünde web aramasını kapat", "Başlat menüsündeki aramalar Bing'e gitmez; sadece bilgisayarında arar, daha hızlı açılır.")
            }
        };

        var look = new TweakGroup
        {
            Name = Loc.T("GÖRÜNÜM"),
            Items = new ObservableCollection<TweakItem>
            {
                Item("dark-theme", "Karanlık tema", "Windows ve uygulamalar koyu renkli olur."),
                Item("end-task", "Görev çubuğunda 'Görevi sonlandır' (Windows 11)", "Donan oyunu görev çubuğuna sağ tıklayıp tek tıkla kapatabilirsin."),
                Item("classic-context", "Klasik sağ tık menüsü (Windows 11)", "Windows 11'in kısaltılmış sağ tık menüsü yerine tam menü direkt açılır."),
                Item("taskbar-left", "Görev çubuğunu sola hizala (Windows 11)", "Başlat butonu ve simgeler eski Windows gibi solda durur."),
                Item("widgets-off", "Pencere öğelerini (Widgets) kapat", "Haber ve hava durumu panelini kapatır; arka planda çalışmaz.", "med"),
                Item("hide-search-box", "Görev çubuğundaki arama kutusunu gizle", "Arama yine Başlat menüsünden ya da Win tuşuyla çalışır."),
                Item("show-file-ext", "Dosya uzantılarını göster", "\"oyun.exe\", \"resim.png\" gibi dosya türleri görünür; sahte dosyaları ayırt etmek kolaylaşır."),
                Item("show-hidden-files", "Gizli dosyaları göster", "AppData gibi gizli klasörler Dosya Gezgini'nde görünür."),
                Item("explorer-this-pc", "Dosya Gezgini 'Bu bilgisayar'da açılsın", "Gezgin açılınca diskler direkt görünür.")
            }
        };

        foreach (var g in new[] { game, privacy, look })
            for (var i = g.Items.Count - 1; i >= 0; i--)
                if (!TweakEngine.IsSupported(g.Items[i].Id)) g.Items.RemoveAt(i);

        return new List<TweakGroup> { game, privacy, look }.Where(g => g.Items.Count > 0).ToList();
    }
}
