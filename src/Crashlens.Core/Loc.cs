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
        CrashKind.GpuReset => T("Graphics reset", "Ekran kartı sıfırlandı"),
        CrashKind.DiskError => T("Disk error", "Disk hatası"),
        _ => k.ToString(),
    };

    public static string KindMeaning(CrashKind k) => k switch
    {
        CrashKind.PowerButton => T("The power button was held until the PC turned off — usually after a freeze.",
                                   "Güç tuşuna bilgisayar kapanana kadar basılı tutuldu — genelde bir donmadan sonra."),
        CrashKind.SuddenReset => T("The PC turned off or restarted without a blue screen: a hard freeze, a power cut, the power supply (PSU), or the reset button.",
                                   "Bilgisayar mavi ekran olmadan kapandı ya da yeniden başladı: tam donma, elektrik kesintisi, güç kaynağı (PSU) ya da yeniden başlatma tuşu."),
        CrashKind.HardwareError => T("The CPU, memory or a PCIe device reported an error to Windows. A corrected error did not stop the PC; a fatal one did.",
                                     "İşlemci, bellek ya da bir PCIe cihazı Windows'a hata bildirdi. Düzeltilen hata bilgisayarı durdurmadı; ölümcül olan durdurdu."),
        CrashKind.GpuReset => T("The graphics driver stopped responding; Windows reset it and the PC kept running (the screen may have gone black for a moment).",
                                "Ekran kartı sürücüsü yanıt vermeyi kesti; Windows onu sıfırladı ve bilgisayar çalışmaya devam etti (ekran bir an kararmış olabilir)."),
        CrashKind.DiskError => T("A disk could not read or write some data, or Windows found damage on it.",
                                 "Bir disk bazı verileri okuyamadı ya da yazamadı, ya da Windows diskte hasar buldu."),
        _ => "",
    };

    public static string KindAdvice(CrashKind k) => k switch
    {
        CrashKind.SuddenReset => T("If you did not press reset: check the power supply (PSU) and power cable, and look for a freeze (RAM/CPU stability, temperatures).",
                                   "Yeniden başlatma tuşuna sen basmadıysan: güç kaynağını (PSU) ve güç kablosunu kontrol et; donmaya neyin yol açtığına bak (RAM/işlemci kararlılığı, sıcaklık)."),
        CrashKind.PowerButton => T("Nothing to fix by itself; if the PC had frozen first, treat it like a freeze.",
                                   "Tek başına düzeltilecek bir şey yok; öncesinde donduysa donma gibi ele al."),
        CrashKind.HardwareError => T("Reset BIOS to defaults, test RAM, check temperatures. For a PCIe device: reseat it and update its firmware.",
                                     "BIOS'u varsayılana al, RAM'i test et, sıcaklıklara bak. PCIe cihazıysa: yuvasına yeniden tak, donanım yazılımını güncelle."),
        CrashKind.GpuReset => T("Reinstall the graphics driver cleanly; remove any GPU overclock; check the card's power cables.",
                                "Ekran kartı sürücüsünü temiz kur; ekran kartı hız aşırtmasını kaldır; kartın güç kablolarını kontrol et."),
        CrashKind.DiskError => T("Back up that disk, then check its health with its maker's tool or CrystalDiskInfo. For a USB drive, try another cable and port.",
                                 "O diskteki verileri yedekle, sonra sağlığını üreticisinin aracıyla ya da CrystalDiskInfo ile kontrol et. USB diskse başka bir kablo ve port dene."),
        _ => "",
    };
}
