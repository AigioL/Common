using Windows.Win32.Storage;

#pragma warning disable IDE0130 // 命名空间与文件夹结构不匹配
namespace System;

#pragma warning disable IDE1006 // 命名样式
public static partial class ___DiskKindEnumExtensions
#pragma warning restore IDE1006 // 命名样式
{
    /// <summary>
    /// 判断是否为固态硬盘或闪存/持久内存等无机械寻道存储介质
    /// </summary>
    public static bool IsSSD(this DiskKind kind) => kind is
        DiskKind.SSD or
        DiskKind.SSD_NVMe or
        DiskKind.SSD_SATA or
        DiskKind.SSD_USB or
        DiskKind.SSD_SAS or
        DiskKind.SSD_SCSI or
        DiskKind.SSD_RAID or
        DiskKind.SSD_Spaces or
        DiskKind.SSD_Virtual or
        DiskKind.SSD_SD or
        DiskKind.SSD_MMC or
        DiskKind.SSD_UFS or
        DiskKind.SSD_SCM or
        DiskKind.SSD_NVMeoF or
        DiskKind.SSD_iSCSI or
        DiskKind.SSD_FibreChannel or
        DiskKind.SSD_1394 or
        DiskKind.SSD_ATAPI or
        DiskKind.SSD_SSA;
}