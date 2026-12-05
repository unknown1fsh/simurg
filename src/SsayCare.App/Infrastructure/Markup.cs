using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using SsayCare.App.ViewModels;
using SsayCare.Core.Actions;
using SsayCare.Localization;
using Wpf.Ui.Controls;

namespace SsayCare.App.Infrastructure;

/// <summary>XAML'de <c>{l:Loc nav.dashboard}</c>. Dil yeniden başlatmada değiştiği için dinamik güncelleme gerekmez.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(Key);
}

/// <summary>Navigasyon simge adı → WPF-UI simgesi. Bilinmeyen ad çökme değil nötr simge üretir.</summary>
public sealed class SymbolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string name && Enum.TryParse<SymbolRegular>(name, out var symbol) ? symbol : SymbolRegular.Circle24;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Risk seviyesi → rozet fırçası (Styles.xaml'deki <c>Risk.*</c> kaynakları).</summary>
public sealed class RiskBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value switch
        {
            RiskLevel risk => Find("Risk." + risk),
            SsayCare.Core.Reports.ReportStatus status => Find("Status." + status),
            _ => Brushes.Gray,
        };

    private static Brush Find(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Rapor durumu → durum simgesi; rozet metniyle birlikte gösterilir (renk ve simge tek başına anlam taşımaz).</summary>
public sealed class StatusSymbolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value switch
        {
            SsayCare.Core.Reports.ReportStatus.Good => SymbolRegular.CheckmarkCircle24,
            SsayCare.Core.Reports.ReportStatus.Warning => SymbolRegular.Warning24,
            SsayCare.Core.Reports.ReportStatus.Bad => SymbolRegular.ErrorCircle24,
            SsayCare.Core.Reports.ReportStatus.Info => SymbolRegular.Info24,
            _ => SymbolRegular.QuestionCircle24,
        };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>null / boş metin → Collapsed. Boş uyarı kutuları yer kaplamaz.</summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is null || value is string { Length: 0 } ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
