namespace Crashlens.Core;

/// <summary>A known stop code: its Windows name and what it usually means, in plain words.</summary>
public sealed record BugCheckInfo(uint Code, string Name, string MeaningEn, string MeaningTr, string AdviceEn, string AdviceTr)
{
    public string Meaning => Loc.IsTurkish ? MeaningTr : MeaningEn;
    public string Advice => Loc.IsTurkish ? AdviceTr : AdviceEn;
}

/// <summary>The stop codes people actually run into, with a likely cause for each.</summary>
public static class BugCheckCatalog
{
    private const string DriverEn = "Update or roll back recently changed drivers (GPU, chipset, network, audio).";
    private const string DriverTr = "Son değişen sürücüleri güncelle ya da geri al (ekran kartı, yonga seti, ağ, ses).";
    private const string MemEn = "Test the RAM (MemTest86 / TestMem5); if it fails, run without EXPO/XMP.";
    private const string MemTr = "RAM'i test et (MemTest86 / TestMem5); hata çıkarsa EXPO/XMP kapalı çalıştır.";

    private static readonly Dictionary<uint, BugCheckInfo> Known = new[]
    {
        new BugCheckInfo(0x0A, "IRQL_NOT_LESS_OR_EQUAL",
            "A driver touched memory it was not allowed to.", "Bir sürücü izin verilmeyen bir belleğe erişti.",
            DriverEn + " " + MemEn, DriverTr + " " + MemTr),
        new BugCheckInfo(0xD1, "DRIVER_IRQL_NOT_LESS_OR_EQUAL",
            "A driver accessed invalid memory.", "Bir sürücü geçersiz belleğe erişti.", DriverEn, DriverTr),
        new BugCheckInfo(0x1A, "MEMORY_MANAGEMENT",
            "Windows found its memory bookkeeping corrupted.", "Windows bellek yönetiminde bozulma buldu.", MemEn, MemTr),
        new BugCheckInfo(0x50, "PAGE_FAULT_IN_NONPAGED_AREA",
            "Something read memory that does not exist.", "Var olmayan bir bellek adresi okundu.", DriverEn + " " + MemEn, DriverTr + " " + MemTr),
        new BugCheckInfo(0x3B, "SYSTEM_SERVICE_EXCEPTION",
            "A system call crashed inside a driver.", "Bir sistem çağrısı bir sürücünün içinde çöktü.", DriverEn, DriverTr),
        new BugCheckInfo(0x7E, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED",
            "A system thread hit an error nobody caught.", "Bir sistem iş parçacığı yakalanmayan bir hata verdi.", DriverEn, DriverTr),
        new BugCheckInfo(0x1E, "KMODE_EXCEPTION_NOT_HANDLED",
            "Kernel code hit an unhandled error.", "Çekirdek kodu yakalanmayan bir hata verdi.", DriverEn, DriverTr),
        new BugCheckInfo(0x9F, "DRIVER_POWER_STATE_FAILURE",
            "A driver hung while sleeping or waking.", "Bir sürücü uyku/uyanma sırasında takıldı.",
            "Update chipset/USB/network drivers; check sleep settings.", "Yonga seti/USB/ağ sürücülerini güncelle; uyku ayarlarını kontrol et."),
        new BugCheckInfo(0x101, "CLOCK_WATCHDOG_TIMEOUT",
            "A CPU core stopped answering.", "Bir işlemci çekirdeği yanıt vermeyi kesti.",
            "Usually CPU/BIOS instability: update BIOS, remove CPU overclock/PBO curve offsets.", "Genelde işlemci/BIOS kararsızlığı: BIOS'u güncelle, işlemci hız aşırtmasını ve PBO eğri ayarlarını kaldır."),
        new BugCheckInfo(0x124, "WHEA_UNCORRECTABLE_ERROR",
            "The hardware reported a fatal error.", "Donanım ölümcül bir hata bildirdi.",
            "Hardware or overclock: reset BIOS defaults, test RAM, check temperatures and PSU.", "Donanım ya da hız aşırtma: BIOS'u varsayılana al, RAM'i test et, sıcaklık ve PSU'yu kontrol et."),
        new BugCheckInfo(0x116, "VIDEO_TDR_FAILURE",
            "The graphics driver stopped responding and could not recover.", "Ekran kartı sürücüsü takıldı ve toparlanamadı.",
            "Clean-install the GPU driver (DDU); remove GPU overclock.", "Ekran kartı sürücüsünü temiz kur (DDU); GPU hız aşırtmasını kaldır."),
        new BugCheckInfo(0x117, "VIDEO_TDR_TIMEOUT_DETECTED",
            "The graphics driver timed out.", "Ekran kartı sürücüsü zaman aşımına uğradı.",
            "Clean-install the GPU driver (DDU); remove GPU overclock.", "Ekran kartı sürücüsünü temiz kur (DDU); GPU hız aşırtmasını kaldır."),
        new BugCheckInfo(0x133, "DPC_WATCHDOG_VIOLATION",
            "A driver held the CPU for too long.", "Bir sürücü işlemciyi çok uzun süre meşgul etti.",
            "Update storage (NVMe/SATA) firmware and chipset drivers.", "Diskin (NVMe/SATA) donanım yazılımını ve yonga seti sürücülerini güncelle."),
        new BugCheckInfo(0x139, "KERNEL_SECURITY_CHECK_FAILURE",
            "Windows found corrupted kernel data.", "Windows bozulmuş çekirdek verisi buldu.", DriverEn + " " + MemEn, DriverTr + " " + MemTr),
        new BugCheckInfo(0xEF, "CRITICAL_PROCESS_DIED",
            "A process Windows cannot live without stopped.", "Windows'un vazgeçilmez bir süreci kapandı.",
            "Run 'sfc /scannow' and check the system disk.", "'sfc /scannow' çalıştır ve sistem diskini kontrol et."),
        new BugCheckInfo(0x7A, "KERNEL_DATA_INPAGE_ERROR",
            "Windows could not read needed data from disk.", "Windows gerekli veriyi diskten okuyamadı.",
            "Check the system disk health and its cable/slot.", "Sistem diskinin sağlığını ve kablosunu/yuvasını kontrol et."),
        new BugCheckInfo(0x154, "UNEXPECTED_STORE_EXCEPTION",
            "Windows' compressed memory store hit an error, usually because of the disk or RAM.", "Windows'un sıkıştırılmış bellek deposu hata verdi; çoğu zaman disk ya da RAM kaynaklı.",
            "Check disk health; update storage firmware.", "Disk sağlığını kontrol et; diskin donanım yazılımını güncelle."),
        new BugCheckInfo(0x1CA, "SYNTHETIC_WATCHDOG_TIMEOUT",
            "The system froze for so long that Windows stopped it on purpose.", "Sistem o kadar uzun süre dondu ki Windows onu kendisi durdurdu.",
            "A freeze: often RAM/CPU instability or a stuck driver. " + MemEn, "Donma: çoğu zaman RAM/CPU kararsızlığı ya da takılan bir sürücü. " + MemTr),
        new BugCheckInfo(0x19, "BAD_POOL_HEADER",
            "Kernel memory was overwritten.", "Çekirdek belleğinin üzerine yazıldı.", DriverEn + " " + MemEn, DriverTr + " " + MemTr),
        new BugCheckInfo(0xC2, "BAD_POOL_CALLER",
            "A driver misused kernel memory.", "Bir sürücü çekirdek belleğini yanlış kullandı.", DriverEn, DriverTr),
        new BugCheckInfo(0x109, "CRITICAL_STRUCTURE_CORRUPTION",
            "Protected kernel code or data was changed.", "Korunan çekirdek kodu ya da verisi değişti.", MemEn + " " + DriverEn, MemTr + " " + DriverTr),
        new BugCheckInfo(0x7F, "UNEXPECTED_KERNEL_MODE_TRAP",
            "The CPU raised an error the Windows kernel could not handle.", "İşlemci, Windows çekirdeğinin işleyemediği bir hata verdi.",
            "Often hardware: test RAM, check temperatures.", "Çoğu zaman donanım: RAM'i test et, sıcaklıklara bak."),
    }.ToDictionary(i => i.Code);

    public static BugCheckInfo? Find(uint code) => Known.GetValueOrDefault(code);

    public static string NameOf(uint code) => Find(code)?.Name ?? $"0x{code:X}";
}
