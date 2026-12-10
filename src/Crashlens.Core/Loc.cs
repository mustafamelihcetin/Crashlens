using System.Globalization;

namespace Crashlens.Core;

/// <summary>English or Turkish, picked from the Windows display language.</summary>
public static class Loc
{
    public static bool IsTurkish { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

    public static string T(string en, string tr) => IsTurkish ? tr : en;

    public static string KindName(CrashKind k) => k switch
    {
        CrashKind.BlueScreen => T("Blue screen", "Mavi ekran"),
        CrashKind.PowerButton => T("Forced power-off", "Güç tuşuyla kapatma"),
        CrashKind.SuddenReset => T("Sudden reset", "Ani kapanma"),
        CrashKind.HardwareError => T("Hardware error", "Donanım hatası"),
        _ => k.ToString(),
    };

    public static string KindMeaning(CrashKind k) => k switch
    {
        CrashKind.PowerButton => T("The power button was held until the PC turned off — usually after a freeze.",
                                   "Güç tuşuna bilgisayar kapanana kadar basılı tutuldu — genelde bir donmadan sonra."),
        CrashKind.SuddenReset => T("The PC turned off or restarted without a blue screen: a hard freeze, a power cut, the PSU, or the reset button.",
                                   "Bilgisayar mavi ekran olmadan kapandı ya da yeniden başladı: tam donma, elektrik kesintisi, PSU ya da reset tuşu."),
        CrashKind.HardwareError => T("The CPU, memory or a PCIe device reported an error to Windows.",
                                     "İşlemci, bellek ya da bir PCIe cihazı Windows'a hata bildirdi."),
        _ => "",
    };
}
