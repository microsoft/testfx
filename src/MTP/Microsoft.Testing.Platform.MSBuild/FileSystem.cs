// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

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

    // FileMode.CreateNew (rather than Create) fails if anything already exists at 'path', including a file or a
    // symbolic link. The existence check and the creation are a single atomic operation, so an existing file is
    // never truncated and an existing link is never followed.
    public Stream CreateNew(string path) => new FileStream(path, FileMode.CreateNew);

    public bool Exist(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public void WriteAllText(string path, string? contents) => File.WriteAllText(path, contents);
}
