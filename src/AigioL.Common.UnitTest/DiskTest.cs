using Windows.Win32.Storage;

namespace AigioL.Common.UnitTest;

public sealed class DiskTest : BaseUnitTest
{
    [Fact]
    public void All()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            return;

        var drives = DriveInfo.GetDrives();
        for (int i = 0; i < drives.Length; i++)
        {
            var it = drives[i];
            var path = it.RootDirectory.FullName;
            var diskKind = DiskKindDetector.GetDiskKind(path);
            Console.WriteLine($"Drive: {path}, DiskKind: {diskKind}");
        }
    }
}
