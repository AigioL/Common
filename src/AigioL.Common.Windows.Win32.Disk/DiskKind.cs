namespace Windows.Win32.Storage;

/// <summary>
/// 磁盘类型
/// </summary>
public enum DiskKind : byte
{
    /// <summary>
    /// 未知类型的磁盘
    /// </summary>
    Unknown,

    /// <summary>
    /// 网络磁盘
    /// </summary>
    Network,

    /// <summary>
    /// 机械硬盘
    /// </summary>
    HDD,

    /// <summary>
    /// RAID 阵列（驱动未暴露底层介质为 SSD 或 HDD）
    /// </summary>
    RAID,

    /// <summary>
    /// 固态硬盘（其他或未知接口协议）
    /// </summary>
    SSD,

    /// <summary>
    /// NVMe 固态硬盘（<c>BusTypeNvme</c>）
    /// </summary>
    SSD_NVMe,

    /// <summary>
    /// SATA / ATA 固态硬盘（<c>BusTypeSata</c>、<c>BusTypeAta</c>）
    /// </summary>
    SSD_SATA,

    /// <summary>
    /// USB 接口固态硬盘或闪存盘（<c>BusTypeUsb</c>）
    /// </summary>
    SSD_USB,

    /// <summary>
    /// SAS 企业级固态硬盘（<c>BusTypeSas</c>）
    /// </summary>
    SSD_SAS,

    /// <summary>
    /// SCSI 接口固态硬盘（<c>BusTypeScsi</c>，常见于虚拟机或部分控制器驱动）
    /// </summary>
    SSD_SCSI,

    /// <summary>
    /// RAID 阵列固态硬盘（<c>BusTypeRAID</c>）
    /// </summary>
    SSD_RAID,

    /// <summary>
    /// Windows 存储空间固态池（<c>BusTypeSpaces</c>）
    /// </summary>
    SSD_Spaces,

    /// <summary>
    /// 虚拟磁盘固态介质（<c>BusTypeVirtual</c>、<c>BusTypeFileBackedVirtual</c> 无法追踪宿主时）
    /// </summary>
    SSD_Virtual,

    /// <summary>
    /// SD 存储卡（<c>BusTypeSd</c>）
    /// </summary>
    SSD_SD,

    /// <summary>
    /// MMC / eMMC 嵌入式闪存（<c>BusTypeMmc</c>）
    /// </summary>
    SSD_MMC,

    /// <summary>
    /// UFS 通用闪存存储（<c>BusTypeUfs</c>）
    /// </summary>
    SSD_UFS,

    /// <summary>
    /// SCM 持久内存 / 存储级内存（<c>BusTypeSCM</c>，如 NVDIMM）
    /// </summary>
    SSD_SCM,

    /// <summary>
    /// NVMe-oF 网络 NVMe 固态存储（<c>BusTypeNvmeof</c>）
    /// </summary>
    SSD_NVMeoF,

    /// <summary>
    /// iSCSI 网络块固态存储（<c>BusTypeiScsi</c>）
    /// </summary>
    SSD_iSCSI,

    /// <summary>
    /// 光纤通道 SAN 固态存储（<c>BusTypeFibre</c>）
    /// </summary>
    SSD_FibreChannel,

    /// <summary>
    /// IEEE 1394 (FireWire) 固态存储（<c>BusType1394</c>）
    /// </summary>
    SSD_1394,

    /// <summary>
    /// ATAPI 接口无寻道惩罚存储（<c>BusTypeAtapi</c>）
    /// </summary>
    SSD_ATAPI,

    /// <summary>
    /// SSA 接口固态存储（<c>BusTypeSsa</c>）
    /// </summary>
    SSD_SSA,
}
