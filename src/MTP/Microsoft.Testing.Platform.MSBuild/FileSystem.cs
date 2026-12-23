// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.ComponentModel;

using Microsoft.Win32.SafeHandles;

namespace Microsoft.Testing.Platform.MSBuild;

internal sealed class FileSystem : IFileSystem
{
    public void CopyFile(string source, string destination)
    {
        using FileStream fileRead = File.OpenRead(source);
        using FileStream fs = new(destination, FileMode.Create);
        {
            fileRead.CopyTo(fs);
        }
    }

    public void CreateDirectory(string directory) => Directory.CreateDirectory(directory);

    // FileMode.CreateNew (rather than Create) fails if anything already exists at 'path', so an existing file is never
    // truncated. On Unix, it also fails for any symbolic link, even one whose target does not exist. On Windows, it
    // follows such a dangling link and creates the link's target, so it goes through CreateFileW with
    // FILE_FLAG_OPEN_REPARSE_POINT instead. In both cases, the existence check and the creation are one atomic step.
    public Stream CreateNew(string path)
    {
        // IDE0046 is suppressed on purpose: a conditional expression's forced-false mutant would be equivalent on the
        // Linux mutation host, so the guard stays an 'if' whose negation is measured.
#pragma warning disable IDE0046 // Convert to conditional expression
        // Stryker disable once Block: This Windows-only body never runs on the Linux mutation host.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return CreateNewWithoutFollowingLinks(path);
        }
#pragma warning restore IDE0046 // Convert to conditional expression

        return new FileStream(path, FileMode.CreateNew);
    }

    public bool Exist(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public void WriteAllText(string path, string? contents) => File.WriteAllText(path, contents);

    // Stryker disable once Conditional,Logical,String,Bitwise,Boolean,Statement,Equality,Block,Unary: This native implementation is only reached on Windows.
    private static FileStream CreateNewWithoutFollowingLinks(string path)
    {
        const uint GenericWrite = 0x40000000;
        const uint FileShareRead = 0x00000001;
        const uint CreateNewDisposition = 1;
        const uint FileAttributeNormal = 0x00000080;
        const uint FileFlagOpenReparsePoint = 0x00200000;
        const int ErrorAccessDenied = 5;

        // The extended-length prefix keeps long paths working, as FileStream does; GetFullPath already normalized it.
        // DOS device paths ('\\?\' and '\\.\') are passed through: only plain UNC paths ('\\server\share') get the
        // '\\?\UNC\' form.
        string fullPath = Path.GetFullPath(path);
        string nativePath = fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal)
            ? fullPath
            : fullPath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + fullPath.Substring(2)
                : @"\\?\" + fullPath;
        SafeFileHandle handle = CreateFile(nativePath, GenericWrite, FileShareRead, 0, CreateNewDisposition, FileAttributeNormal | FileFlagOpenReparsePoint, 0);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            string message = $"{new Win32Exception(error).Message} : '{fullPath}'";

            // Keep the exception types that FileStream throws, which callers handle.
            throw error == ErrorAccessDenied
                ? new UnauthorizedAccessException(message)
                : new IOException(message, unchecked((int)0x80070000) | error);
        }

        try
        {
            return new FileStream(handle, FileAccess.Write);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        nint securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        nint templateFile);
}
