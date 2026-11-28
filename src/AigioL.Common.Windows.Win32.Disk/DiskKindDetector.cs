using Microsoft.Win32.SafeHandles;
using System.Runtime.Versioning;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.Storage.Vhd;
using Windows.Win32.System.Ioctl;

namespace Windows.Win32.Storage;

/// <summary>
/// 磁盘类型检测
/// </summary>
[SupportedOSPlatform("windows6.1")]
public static partial class DiskKindDetector
{
    /// <summary>
    /// 判断路径/盘符底层实际所属磁盘类型（若是 VHD/VHDX 虚拟盘，会递归追踪宿主 .vhdx 所在盘）
    /// </summary>
    public static DiskKind GetDiskKind(string pathOrDrive) =>
        GetDiskKind(pathOrDrive, out _);

    /// <summary>
    /// 判断路径/盘符底层实际所属磁盘类型，并输出最外层宿主虚拟磁盘文件路径（若存在）
    /// </summary>
    public static DiskKind GetDiskKind(string pathOrDrive, out string? backingVhdPath)
    {
        backingVhdPath = null;
        if (string.IsNullOrWhiteSpace(pathOrDrive))
            return DiskKind.Unknown;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return GetDiskKindCore(pathOrDrive, visited, ref backingVhdPath, depth: 0);
    }

    static unsafe DiskKind GetDiskKindCore(
        string pathOrDevice,
        HashSet<string> visited,
        ref string? backingVhdPath,
        int depth)
    {
        if (depth > 8 || string.IsNullOrWhiteSpace(pathOrDevice))
            return DiskKind.Unknown;
        string devicePath;
        if (pathOrDevice.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
        {
            // 宿主卷没有盘符时，直接按卷 GUID 打开（去掉末尾反斜杠）
            devicePath = pathOrDevice.TrimEnd('\\');
        }
        else if (IsUncNetworkPath(pathOrDevice))
        {
            return DiskKind.Network;
        }
        else
        {
            var root = Path.GetPathRoot(pathOrDevice);
            if (string.IsNullOrEmpty(root) || root.Length < 2 || root[1] != ':')
                return DiskKind.Unknown;
            var driveInfo = new DriveInfo(root);
            if (driveInfo.DriveType == DriveType.Network)
                return DiskKind.Network;
            if (driveInfo.DriveType is not (DriveType.Fixed or DriveType.Removable))
                return DiskKind.Unknown;
            devicePath = $@"\\.\{char.ToUpperInvariant(root[0])}:";
        }
        if (!visited.Add(devicePath))
            return DiskKind.Unknown;
        using var handle = PInvoke.CreateFile(
            devicePath,
            dwDesiredAccess: 0, // 仅查询属性，无需管理员权限
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
            default,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            0,
            default);
        if (handle.IsInvalid)
            return DiskKind.Unknown;
        // 1. 先查设备总线类型：若是 VHD/VHDX（FileBackedVirtual），反查宿主 .vhdx 路径并递归判断宿主盘
        var hasBusType = TryGetBusType(handle, out var busType);
        if (hasBusType &&
            busType == STORAGE_BUS_TYPE.BusTypeFileBackedVirtual &&
            TryGetVirtualDiskHostInfo(handle, out var hostVolumeName, out var relativePath))
        {
            // 情况 A：.vhdx 存放在 SMB / UNC 网络共享上
            if (IsUncNetworkPath(hostVolumeName) || IsUncNetworkPath(relativePath))
            {
                backingVhdPath ??= CombineVhdPath(hostVolumeName, relativePath);
                return DiskKind.Network;
            }
            // 情况 B：尝试将宿主卷 GUID（\\?\Volume{...}）映射为盘符（如 C:\）
            var hostMountPath = TryGetFirstMountPath(hostVolumeName);
            var nextTarget = !string.IsNullOrEmpty(hostMountPath) ? hostMountPath : hostVolumeName;
            if (!string.IsNullOrEmpty(nextTarget))
            {
                backingVhdPath ??= CombineVhdPath(hostMountPath ?? hostVolumeName, relativePath);
                var hostKind = GetDiskKindCore(nextTarget, visited, ref backingVhdPath, depth + 1);
                if (hostKind != DiskKind.Unknown)
                    return hostKind;
            }
        }
        // 部分驱动在设备描述符中报 BusTypeUnknown / BusTypeScsi，补充查适配器总线类型
        if ((!hasBusType || busType is STORAGE_BUS_TYPE.BusTypeUnknown or STORAGE_BUS_TYPE.BusTypeScsi) &&
            TryGetAdapterBusType(handle, out var adapterBusType) &&
            adapterBusType != STORAGE_BUS_TYPE.BusTypeUnknown)
        {
            busType = adapterBusType;
            hasBusType = true;
        }
        // 纯固态/闪存/持久内存协议无需依赖寻道惩罚查询，直接判定
        if (hasBusType && TryMapInherentSsdKind(busType, out var inherentSsdKind))
            return inherentSsdKind;
        // 2. 查询寻道惩罚属性区分 SSD / HDD，并结合总线类型细分具体固态接口协议
        STORAGE_PROPERTY_QUERY query = new()
        {
            PropertyId = STORAGE_PROPERTY_ID.StorageDeviceSeekPenaltyProperty,
            QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery,
        };
        DEVICE_SEEK_PENALTY_DESCRIPTOR result = default;
        if (PInvoke.DeviceIoControl(
            handle,
            PInvoke.IOCTL_STORAGE_QUERY_PROPERTY,
            new ReadOnlySpan<byte>(&query, sizeof(STORAGE_PROPERTY_QUERY)),
            new Span<byte>(&result, sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR)),
            out _,
            default))
        {
            if (result.IncursSeekPenalty)
                return DiskKind.HDD;
            return hasBusType ? MapSsdKind(busType) : DiskKind.SSD;
        }
        if (hasBusType && busType == STORAGE_BUS_TYPE.BusTypeRAID)
            return DiskKind.RAID;
        return DiskKind.Unknown;
    }

    static bool TryMapInherentSsdKind(STORAGE_BUS_TYPE busType, out DiskKind kind)
    {
        kind = busType switch
        {
            STORAGE_BUS_TYPE.BusTypeNvme => DiskKind.SSD_NVMe,
            STORAGE_BUS_TYPE.BusTypeNvmeof => DiskKind.SSD_NVMeoF,
            STORAGE_BUS_TYPE.BusTypeSd => DiskKind.SSD_SD,
            STORAGE_BUS_TYPE.BusTypeMmc => DiskKind.SSD_MMC,
            STORAGE_BUS_TYPE.BusTypeUfs => DiskKind.SSD_UFS,
            STORAGE_BUS_TYPE.BusTypeSCM => DiskKind.SSD_SCM,
            _ => DiskKind.Unknown,
        };
        return kind != DiskKind.Unknown;
    }

    static DiskKind MapSsdKind(STORAGE_BUS_TYPE busType) => busType switch
    {
        STORAGE_BUS_TYPE.BusTypeNvme => DiskKind.SSD_NVMe,
        STORAGE_BUS_TYPE.BusTypeSata or STORAGE_BUS_TYPE.BusTypeAta => DiskKind.SSD_SATA,
        STORAGE_BUS_TYPE.BusTypeUsb => DiskKind.SSD_USB,
        STORAGE_BUS_TYPE.BusTypeSas => DiskKind.SSD_SAS,
        STORAGE_BUS_TYPE.BusTypeScsi => DiskKind.SSD_SCSI,
        STORAGE_BUS_TYPE.BusTypeRAID => DiskKind.SSD_RAID,
        STORAGE_BUS_TYPE.BusTypeSpaces => DiskKind.SSD_Spaces,
        STORAGE_BUS_TYPE.BusTypeVirtual or STORAGE_BUS_TYPE.BusTypeFileBackedVirtual => DiskKind.SSD_Virtual,
        STORAGE_BUS_TYPE.BusTypeSd => DiskKind.SSD_SD,
        STORAGE_BUS_TYPE.BusTypeMmc => DiskKind.SSD_MMC,
        STORAGE_BUS_TYPE.BusTypeUfs => DiskKind.SSD_UFS,
        STORAGE_BUS_TYPE.BusTypeSCM => DiskKind.SSD_SCM,
        STORAGE_BUS_TYPE.BusTypeNvmeof => DiskKind.SSD_NVMeoF,
        STORAGE_BUS_TYPE.BusTypeiScsi => DiskKind.SSD_iSCSI,
        STORAGE_BUS_TYPE.BusTypeFibre => DiskKind.SSD_FibreChannel,
        STORAGE_BUS_TYPE.BusType1394 => DiskKind.SSD_1394,
        STORAGE_BUS_TYPE.BusTypeAtapi => DiskKind.SSD_ATAPI,
        STORAGE_BUS_TYPE.BusTypeSsa => DiskKind.SSD_SSA,
        _ => DiskKind.SSD,
    };

    static unsafe bool TryGetBusType(SafeFileHandle handle, out STORAGE_BUS_TYPE busType)
    {
        busType = STORAGE_BUS_TYPE.BusTypeUnknown;
        STORAGE_PROPERTY_QUERY query = new()
        {
            PropertyId = STORAGE_PROPERTY_ID.StorageDeviceProperty,
            QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery,
        };
        STORAGE_DEVICE_DESCRIPTOR descriptor = default;
        var minRequiredBytes = (uint)((byte*)&descriptor.BusType - (byte*)&descriptor + sizeof(STORAGE_BUS_TYPE));
        if (!PInvoke.DeviceIoControl(
            handle,
            PInvoke.IOCTL_STORAGE_QUERY_PROPERTY,
            new ReadOnlySpan<byte>(&query, sizeof(STORAGE_PROPERTY_QUERY)),
            new Span<byte>(&descriptor, sizeof(STORAGE_DEVICE_DESCRIPTOR)),
            out var bytesReturned,
            default) || bytesReturned < minRequiredBytes)
        {
            return false;
        }
        busType = descriptor.BusType;
        return true;
    }

    static unsafe bool TryGetAdapterBusType(SafeFileHandle handle, out STORAGE_BUS_TYPE busType)
    {
        busType = STORAGE_BUS_TYPE.BusTypeUnknown;
        STORAGE_PROPERTY_QUERY query = new()
        {
            PropertyId = STORAGE_PROPERTY_ID.StorageAdapterProperty,
            QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery,
        };
        STORAGE_ADAPTER_DESCRIPTOR descriptor = default;
        var minRequiredBytes = (uint)((byte*)&descriptor.BusType - (byte*)&descriptor + sizeof(byte));
        if (!PInvoke.DeviceIoControl(
            handle,
            PInvoke.IOCTL_STORAGE_QUERY_PROPERTY,
            new ReadOnlySpan<byte>(&query, sizeof(STORAGE_PROPERTY_QUERY)),
            new Span<byte>(&descriptor, sizeof(STORAGE_ADAPTER_DESCRIPTOR)),
            out var bytesReturned,
            default) || bytesReturned < minRequiredBytes)
        {
            return false;
        }
        busType = (STORAGE_BUS_TYPE)descriptor.BusType;
        return true;
    }

    static unsafe bool TryGetVirtualDiskHostInfo(
        SafeFileHandle volumeHandle,
        out string? hostVolumeName,
        out string? relativePath)
    {
        hostVolumeName = null;
        relativePath = null;
        uint bufferSize = 4096;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var buffer = new byte[bufferSize];
            fixed (byte* ptr = buffer)
            {
                var info = (STORAGE_DEPENDENCY_INFO*)ptr;
                info->Version = STORAGE_DEPENDENCY_INFO_VERSION.STORAGE_DEPENDENCY_INFO_VERSION_2;
                uint sizeUsed = 0;
                var status = PInvoke.GetStorageDependencyInformation(
                    volumeHandle,
                    GET_STORAGE_DEPENDENCY_FLAG.GET_STORAGE_DEPENDENCY_FLAG_HOST_VOLUMES,
                    bufferSize,
                    ref *info,
                    ref sizeUsed);
                if (status == WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER && sizeUsed > bufferSize)
                {
                    bufferSize = sizeUsed;
                    continue;
                }
                if (status != WIN32_ERROR.ERROR_SUCCESS)
                    return false;
                uint entryCount = info->NumberEntries;
                if (entryCount == 0)
                    return false;
                // 选 AncestorLevel 最小（最直接宿主）的条目
                var entries = &info->Anonymous.Version2Entries._0;
                int bestIndex = 0;
                for (int i = 1; i < entryCount; i++)
                {
                    if (entries[i].AncestorLevel < entries[bestIndex].AncestorLevel)
                        bestIndex = i;
                }
                ref readonly var entry = ref entries[bestIndex];
                hostVolumeName = entry.HostVolumeName.ToString();
                relativePath = entry.DependentVolumeRelativePath.ToString();
                return !string.IsNullOrEmpty(hostVolumeName) || !string.IsNullOrEmpty(relativePath);
            }
        }
        return false;
    }

    static unsafe string? TryGetFirstMountPath(string? volumeGuidName)
    {
        if (string.IsNullOrWhiteSpace(volumeGuidName))
            return null;
        // GetVolumePathNamesForVolumeNameW 要求卷 GUID 必须以反斜杠结尾
        var normalized = volumeGuidName.EndsWith('\\') ? volumeGuidName : volumeGuidName + '\\';
        char* buffer = stackalloc char[512];
        if (!PInvoke.GetVolumePathNamesForVolumeName(normalized, buffer, 512, out var returnedLength) ||
            returnedLength <= 1)
        {
            return null;
        }
        // 返回的是以 '\0' 分隔的 MULTI_SZ，取第一个挂载点（通常即 "C:\"）
        var first = new string(buffer);
        return string.IsNullOrWhiteSpace(first) ? null : first;
    }

    static bool IsUncNetworkPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        // 普通 UNC（\\server\share），排除本地设备前缀 \\.\ 与卷 GUID \\?\Volume{
        return path.StartsWith(@"\\", StringComparison.Ordinal) &&
               !path.StartsWith(@"\\.\", StringComparison.Ordinal) &&
               !path.StartsWith(@"\\?\", StringComparison.Ordinal);
    }

    static string? CombineVhdPath(string? hostBase, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(hostBase))
            return relativePath;
        if (string.IsNullOrWhiteSpace(relativePath))
            return hostBase;
        return hostBase.TrimEnd('\\') + "\\" + relativePath.TrimStart('\\');
    }
}