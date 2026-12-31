using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace DailyNote
{
    internal static class WorkspaceLocation
    {
        static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
            uint disposition, uint options, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle handle, uint command, IntPtr input, int inputSize,
            [Out] byte[] buffer, int size, out int returned, IntPtr overlapped);

        internal static bool IsDateFolder(string name)
        {
            return Regex.IsMatch(name, @"^20\d\d-\d\d-\d\d$");
        }

        internal static string ProjectSuffix(string path)
        {
            var parent = Directory.GetParent(path);
            if (parent == null) return "";
            string leaf = Path.GetFileName(path);
            return IsDateFolder(parent.Name) ? Path.Combine(parent.Name, leaf) : leaf;
        }

        internal static bool LocalDrive(string path)
        {
            if (String.IsNullOrEmpty(path) || !Regex.IsMatch(path, @"^[A-Za-z]:\\")) return false;
            var type = new DriveInfo(path.Substring(0, 1)).DriveType;
            return type == DriveType.Fixed || type == DriveType.Removable;
        }

        // Inspect parents first. Never probe a file through an intermediate
        // reparse point. A missing project may still have a local conversation.
        internal static bool PlainPath(string path, bool missing)
        {
            try
            {
                if (!LocalDrive(path) || path.Length <= 3 || path.IndexOf(':', 2) >= 0) return false;
                string prefix = path.Substring(0, 3);
                foreach (var name in path.Substring(3).Split('\\'))
                {
                    if (name == "" || name == "." || name == "..") return false;
                    prefix = Path.Combine(prefix, name);
                    var attributes = File.GetAttributes(prefix);
                    if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline))
                        != FileAttributes.Directory) return false;
                }
                return !missing;
            }
            catch (FileNotFoundException) { return missing; }
            catch (DirectoryNotFoundException) { return missing; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        // Inspect only a project junction in a known root. Opening the reparse
        // point itself avoids following an arbitrary link or contacting a server.
        internal static string MovedTo(string source)
        {
            if (String.IsNullOrEmpty(source) || source.Length < 4 || source.IndexOf(':', 2) >= 0) return null;
            try
            {
                var parent = Directory.GetParent(source);
                if (parent == null || parent.Parent == null) return null;
                bool dated = IsDateFolder(parent.Name);
                var root = dated ? parent.Parent : parent;
                if (!WorkspaceScanner.Roots().Contains(root.FullName, Paths) ||
                    !Preferences.ValidRoot(root.FullName) || !WorkspaceScanner.SafeDirectory(parent) ||
                    (File.GetAttributes(source) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) !=
                    (FileAttributes.Directory | FileAttributes.ReparsePoint)) return null;

                const uint openExisting = 3, openLink = 0x00200000, directory = 0x02000000;
                const uint readReparseData = 0x000900A8, mountPoint = 0xA0000003;
                using (var handle = CreateFileW(source, 0, 7, IntPtr.Zero, openExisting, openLink | directory, IntPtr.Zero))
                {
                    var data = new byte[16384];
                    int read;
                    if (handle.IsInvalid || !DeviceIoControl(handle, readReparseData, IntPtr.Zero, 0,
                        data, data.Length, out read, IntPtr.Zero) || read < 16 || BitConverter.ToUInt32(data, 0) != mountPoint)
                        return null;
                    int offset = 16 + BitConverter.ToUInt16(data, 8), size = BitConverter.ToUInt16(data, 10);
                    if (size == 0 || (size % 2) != 0 || offset + size > read) return null;
                    string raw = Encoding.Unicode.GetString(data, offset, size);
                    if (!raw.StartsWith(@"\??\", StringComparison.Ordinal)) return null;
                    string target = TitleIndex.Normalize(raw.Substring(4));
                    if (target.Length < 4 || !Paths.Equals(ProjectSuffix(source), ProjectSuffix(target))) return null;
                    return WorkspaceScanner.Discoverable(target) && WorkspaceScanner.AllowedRoot(target) ? target : null;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }
    }
}
