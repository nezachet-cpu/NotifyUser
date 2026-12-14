using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NotifyUser
{
    /// <summary>
    /// File writes that never follow junctions, symbolic links or mount points.
    ///
    /// A privileged process (SYSTEM) may have to write into directories that a
    /// user controls, e.g. %LOCALAPPDATA%. Path-based APIs follow reparse points,
    /// so a user could redirect such a write to any system file. Here every path
    /// component is opened relative to the handle of its parent with
    /// FILE_OPEN_REPARSE_POINT, reparse points are rejected, and directory handles
    /// are held without FILE_SHARE_DELETE so they cannot be renamed or replaced
    /// while the write is in progress. New files are created with FILE_CREATE
    /// (never opening an existing object) and moved into place by a handle-based
    /// rename, which replaces a directory entry and never writes through a link.
    /// </summary>
    internal static class SafeFileSystem
    {
        private const uint GENERIC_WRITE = 0x40000000;
        private const int STATUS_OBJECT_NAME_COLLISION = unchecked((int)0xC0000035);

        /// <summary>True for an absolute local path with a drive letter (C:\...).</summary>
        internal static bool IsLocalDrivePath(string fullPath)
        {
            string p = StripLongPrefix(fullPath);
            return p.Length >= 3 && IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\';
        }

        /// <summary>Writes the whole file atomically through a temporary file in the same directory.</summary>
        internal static void WriteAllBytesAtomic(string fullPath, byte[] data)
        {
            string path = CheckedPath(fullPath);
            string directory = Path.GetDirectoryName(path);
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(name))
            {
                throw new IOException("Некорректный путь файла: " + fullPath);
            }

            CheckComponent(name);

            using (DirectoryChain chain = DirectoryChain.Open(directory, true))
            {
                string baseName = name.Length > 180 ? name.Substring(0, 180) : name;
                string tempName = "." + baseName + "." + Guid.NewGuid().ToString("N") + ".tmp";

                SafeFileHandle temp = NtOpen(
                    chain.Last,
                    tempName,
                    GENERIC_WRITE | NativeMethods.DELETE | NativeMethods.SYNCHRONIZE | NativeMethods.FILE_READ_ATTRIBUTES,
                    0,
                    NativeMethods.FILE_CREATE,
                    NativeMethods.FILE_NON_DIRECTORY_FILE | NativeMethods.FILE_SYNCHRONOUS_IO_NONALERT | NativeMethods.FILE_OPEN_REPARSE_POINT,
                    tempName);

                using (temp)
                {
                    bool done = false;
                    try
                    {
                        WriteAll(temp, data);
                        if (!NativeMethods.FlushFileBuffers(temp))
                        {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }

                        Rename(temp, chain.Last, name);
                        done = true;
                    }
                    finally
                    {
                        if (!done)
                        {
                            MarkForDeletion(temp);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Opens (or creates) a file for appending. Reparse points and files with
        /// more than one hard link are refused, so the handle always refers to the
        /// regular file that really lives at this path.
        /// </summary>
        internal static SafeFileHandle OpenForAppend(string fullPath, bool createDirectories)
        {
            string path = CheckedPath(fullPath);
            string directory = Path.GetDirectoryName(path);
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(name))
            {
                throw new IOException("Некорректный путь файла: " + fullPath);
            }

            CheckComponent(name);

            using (DirectoryChain chain = DirectoryChain.Open(directory, createDirectories))
            {
                SafeFileHandle file = NtOpen(
                    chain.Last,
                    name,
                    NativeMethods.FILE_APPEND_DATA | NativeMethods.SYNCHRONIZE | NativeMethods.FILE_READ_ATTRIBUTES,
                    NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE,
                    NativeMethods.FILE_OPEN_IF,
                    NativeMethods.FILE_NON_DIRECTORY_FILE | NativeMethods.FILE_SYNCHRONOUS_IO_NONALERT | NativeMethods.FILE_OPEN_REPARSE_POINT,
                    name);

                try
                {
                    if ((GetAttributes(file) & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                    {
                        throw new IOException("Файл является reparse point (ссылкой): " + fullPath);
                    }

                    if (GetLinkCount(file) > 1)
                    {
                        throw new IOException("У файла несколько жёстких ссылок: " + fullPath);
                    }

                    return file;
                }
                catch
                {
                    file.Dispose();
                    throw;
                }
            }
        }

        internal static void WriteAll(SafeFileHandle file, byte[] data)
        {
            int offset = 0;
            while (offset < data.Length)
            {
                byte[] chunk = data;
                int count = data.Length - offset;
                if (offset > 0)
                {
                    chunk = new byte[count];
                    Buffer.BlockCopy(data, offset, chunk, 0, count);
                }

                int written;
                if (!NativeMethods.WriteFile(file, chunk, count, out written, IntPtr.Zero))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                if (written <= 0)
                {
                    throw new IOException("WriteFile не записал данные.");
                }

                offset += written;
            }
        }

        /// <summary>Local drive path without stream names (':' only after the drive letter).</summary>
        private static string CheckedPath(string fullPath)
        {
            string path = StripLongPrefix(fullPath);
            if (!IsLocalDrivePath(path) || path.IndexOf(':', 2) >= 0)
            {
                throw new IOException("Поддерживаются только локальные пути вида C:\\... без потоков NTFS: " + fullPath);
            }

            return path;
        }

        private static string StripLongPrefix(string path)
        {
            if (path.StartsWith("\\\\?\\", StringComparison.Ordinal) && path.Length >= 7 &&
                IsAsciiLetter(path[4]) && path[5] == ':' && path[6] == '\\')
            {
                return path.Substring(4);
            }

            return path;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        private static void CheckComponent(string component)
        {
            if (component.Length == 0 || component == "." || component == ".." ||
                component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                component.IndexOf(':') >= 0 ||
                component.EndsWith(".", StringComparison.Ordinal) ||
                component.EndsWith(" ", StringComparison.Ordinal))
            {
                throw new IOException("Недопустимый элемент пути: \"" + component + "\"");
            }
        }

        private static SafeFileHandle NtOpen(SafeFileHandle root, string name, uint access, uint share, uint disposition, uint options, string displayName)
        {
            if (name.Length > 32000)
            {
                throw new PathTooLongException();
            }

            IntPtr buffer = Marshal.StringToHGlobalUni(name);
            IntPtr unicode = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeMethods.UNICODE_STRING)));
            bool rootAdded = false;
            try
            {
                NativeMethods.UNICODE_STRING us = new NativeMethods.UNICODE_STRING();
                us.Length = (ushort)(name.Length * 2);
                us.MaximumLength = (ushort)(name.Length * 2 + 2);
                us.Buffer = buffer;
                Marshal.StructureToPtr(us, unicode, false);

                NativeMethods.OBJECT_ATTRIBUTES oa = new NativeMethods.OBJECT_ATTRIBUTES();
                oa.Length = Marshal.SizeOf(typeof(NativeMethods.OBJECT_ATTRIBUTES));
                oa.ObjectName = unicode;
                oa.Attributes = NativeMethods.OBJ_CASE_INSENSITIVE;
                if (root != null)
                {
                    root.DangerousAddRef(ref rootAdded);
                    oa.RootDirectory = root.DangerousGetHandle();
                }

                SafeFileHandle handle;
                NativeMethods.IO_STATUS_BLOCK iosb;
                int status = NativeMethods.NtCreateFile(
                    out handle, access, ref oa, out iosb, IntPtr.Zero,
                    NativeMethods.FILE_ATTRIBUTE_NORMAL, share, disposition, options, IntPtr.Zero, 0);

                if (status < 0)
                {
                    if (handle != null)
                    {
                        handle.SetHandleAsInvalid();
                    }

                    throw StatusException(status, displayName);
                }

                return handle;
            }
            finally
            {
                if (rootAdded)
                {
                    root.DangerousRelease();
                }

                Marshal.FreeHGlobal(unicode);
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static Exception StatusException(int status, string name)
        {
            int win32 = NativeMethods.RtlNtStatusToDosError(status);
            string message = new Win32Exception(win32).Message;
            if (status == STATUS_OBJECT_NAME_COLLISION)
            {
                message = "объект уже существует";
            }

            return new IOException("\"" + name + "\": " + message + " (NTSTATUS 0x" + status.ToString("X8") + ")", win32);
        }

        private static uint GetAttributes(SafeFileHandle handle)
        {
            int size = Marshal.SizeOf(typeof(NativeMethods.FILE_BASIC_INFORMATION));
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                NativeMethods.IO_STATUS_BLOCK iosb;
                int status = NativeMethods.NtQueryInformationFile(handle, out iosb, buffer, (uint)size, NativeMethods.FileBasicInformation);
                if (status < 0)
                {
                    throw StatusException(status, "attributes");
                }

                NativeMethods.FILE_BASIC_INFORMATION info =
                    (NativeMethods.FILE_BASIC_INFORMATION)Marshal.PtrToStructure(buffer, typeof(NativeMethods.FILE_BASIC_INFORMATION));
                return info.FileAttributes;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static uint GetLinkCount(SafeFileHandle handle)
        {
            int size = Marshal.SizeOf(typeof(NativeMethods.FILE_STANDARD_INFORMATION));
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                NativeMethods.IO_STATUS_BLOCK iosb;
                int status = NativeMethods.NtQueryInformationFile(handle, out iosb, buffer, (uint)size, NativeMethods.FileStandardInformation);
                if (status < 0)
                {
                    throw StatusException(status, "standard information");
                }

                NativeMethods.FILE_STANDARD_INFORMATION info =
                    (NativeMethods.FILE_STANDARD_INFORMATION)Marshal.PtrToStructure(buffer, typeof(NativeMethods.FILE_STANDARD_INFORMATION));
                return info.NumberOfLinks;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>FILE_RENAME_INFORMATION (x64): ReplaceIfExists @0, RootDirectory @8, FileNameLength @16, FileName @20.</summary>
        private static void Rename(SafeFileHandle file, SafeFileHandle directory, string newName)
        {
            byte[] nameBytes = System.Text.Encoding.Unicode.GetBytes(newName);
            int size = 20 + nameBytes.Length + 2;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            bool added = false;
            try
            {
                for (int i = 0; i < size; i++)
                {
                    Marshal.WriteByte(buffer, i, 0);
                }

                directory.DangerousAddRef(ref added);
                Marshal.WriteByte(buffer, 0, 1);
                Marshal.WriteIntPtr(buffer, 8, directory.DangerousGetHandle());
                Marshal.WriteInt32(buffer, 16, nameBytes.Length);
                Marshal.Copy(nameBytes, 0, IntPtr.Add(buffer, 20), nameBytes.Length);

                NativeMethods.IO_STATUS_BLOCK iosb;
                int status = NativeMethods.NtSetInformationFile(file, out iosb, buffer, (uint)size, NativeMethods.FileRenameInformation);
                if (status < 0)
                {
                    throw StatusException(status, newName);
                }
            }
            finally
            {
                if (added)
                {
                    directory.DangerousRelease();
                }

                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void MarkForDeletion(SafeFileHandle file)
        {
            IntPtr buffer = Marshal.AllocHGlobal(4);
            try
            {
                Marshal.WriteInt32(buffer, 1);
                NativeMethods.IO_STATUS_BLOCK iosb;
                NativeMethods.NtSetInformationFile(file, out iosb, buffer, 1, NativeMethods.FileDispositionInformation);
            }
            catch (Exception)
            {
                // Best effort: a stray temporary file is not an error.
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>Handles of every directory from the volume root down to the target.</summary>
        private sealed class DirectoryChain : IDisposable
        {
            private readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();

            internal SafeFileHandle Last
            {
                get { return handles[handles.Count - 1]; }
            }

            internal static DirectoryChain Open(string directory, bool create)
            {
                string path = StripLongPrefix(directory);
                if (!IsLocalDrivePath(path))
                {
                    throw new IOException("Поддерживаются только локальные пути вида C:\\...: " + directory);
                }

                DirectoryChain chain = new DirectoryChain();
                try
                {
                    string drive = path.Substring(0, 3);
                    chain.handles.Add(NtOpen(
                        null,
                        "\\??\\" + drive,
                        NativeMethods.SYNCHRONIZE | NativeMethods.FILE_TRAVERSE | NativeMethods.FILE_READ_ATTRIBUTES,
                        NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE,
                        NativeMethods.FILE_OPEN,
                        NativeMethods.FILE_DIRECTORY_FILE | NativeMethods.FILE_SYNCHRONOUS_IO_NONALERT,
                        drive));

                    string rest = path.Substring(3).TrimEnd('\\');
                    if (rest.Length > 0)
                    {
                        foreach (string component in rest.Split('\\'))
                        {
                            CheckComponent(component);
                            SafeFileHandle handle = NtOpen(
                                chain.Last,
                                component,
                                NativeMethods.SYNCHRONIZE | NativeMethods.FILE_TRAVERSE | NativeMethods.FILE_LIST_DIRECTORY | NativeMethods.FILE_READ_ATTRIBUTES,
                                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                                create ? NativeMethods.FILE_OPEN_IF : NativeMethods.FILE_OPEN,
                                NativeMethods.FILE_DIRECTORY_FILE | NativeMethods.FILE_SYNCHRONOUS_IO_NONALERT | NativeMethods.FILE_OPEN_REPARSE_POINT,
                                component);
                            chain.handles.Add(handle);

                            if ((GetAttributes(handle) & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                            {
                                throw new IOException("Каталог \"" + component + "\" является junction/symlink/mount point; запись по такому пути запрещена");
                            }
                        }
                    }

                    return chain;
                }
                catch
                {
                    chain.Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                for (int i = handles.Count - 1; i >= 0; i--)
                {
                    handles[i].Dispose();
                }

                handles.Clear();
            }
        }
    }
}
