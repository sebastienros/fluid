using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Fluid.ViewEngine;

/// <summary>
/// Exposes a folder of an <see cref="IFileProvider"/> as if it was its root.
/// </summary>
/// <remarks>
/// Paths can use <c>/</c> or <c>\</c> as separators on any platform, and contain <c>..</c> segments as long as they
/// resolve to the mapped folder. The ones that leave it are handled like files that don't exist.
/// </remarks>
public class FileProviderMapper : IFileProvider, ITemplateFileProvider
{
    private static readonly char[] PathSeparators = { '/', '\\' };

    private readonly IFileProvider _fileProvider;
    private readonly List<string> _mappedSegments = new List<string>();
    private readonly string _pathPrefix;

    public FileProviderMapper(IFileProvider fileProvider, string mappedFolder)
    {
        _fileProvider = fileProvider;

        foreach (var segment in mappedFolder.Split(PathSeparators))
        {
            if (segment.Length > 0 && segment != ".")
            {
                _mappedSegments.Add(segment);
            }
        }

        // Keep the leading separator, if any, as some providers might expect it.
        _pathPrefix = mappedFolder.Length == 0 || Array.IndexOf(PathSeparators, mappedFolder[0]) >= 0 ? "/" : "";
    }

    public IDirectoryContents GetDirectoryContents(string subpath)
    {
        return TryMapPath(subpath, out var path)
            ? _fileProvider.GetDirectoryContents(path)
            : NotFoundDirectoryContents.Singleton;
    }

    public IFileInfo GetFileInfo(string subpath)
    {
        return TryMapPath(subpath, out var path)
            ? _fileProvider.GetFileInfo(path)
            : new NotFoundFileInfo(subpath);
    }

    public ValueTask<TemplateSourceInfo> GetFileInfoAsync(
        string subpath,
        TemplateContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var fileInfo = GetFileInfo(subpath);
        if (fileInfo == null || !fileInfo.Exists || fileInfo.IsDirectory)
        {
            return default;
        }

        return new ValueTask<TemplateSourceInfo>(
            new TemplateSourceInfo(
                fileInfo.LastModified,
                _ => new ValueTask<Stream>(fileInfo.CreateReadStream())));
    }

    public IChangeToken Watch(string filter)
    {
        return TryMapPath(filter, out var mappedFilter)
            ? _fileProvider.Watch(mappedFilter)
            : NullChangeToken.Singleton;
    }

    /// <summary>
    /// Converts a path, or a glob pattern, relative to the mapped folder to one for the underlying provider.
    /// </summary>
    /// <returns><see langword="false"/> if the path leaves the mapped folder.</returns>
    private bool TryMapPath(string subpath, out string path)
    {
        path = null;

        var segments = new List<string>(_mappedSegments);
        var isFolder = true;

        // The segments are resolved here, instead of checking the path the underlying provider resolves, since
        // it only prevents paths from leaving its own root.
        foreach (var segment in (subpath ?? "").Split(PathSeparators))
        {
            isFolder = true;

            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    return false;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            // Windows ignores trailing dots and spaces, so a segment like ".. " is not a reliable name.
            if (segment.Trim('.', ' ').Length == 0)
            {
                return false;
            }

            segments.Add(segment);
            isFolder = false;
        }

        if (segments.Count < _mappedSegments.Count)
        {
            return false;
        }

        for (var i = 0; i < _mappedSegments.Count; i++)
        {
            if (!string.Equals(segments[i], _mappedSegments[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        path = _pathPrefix + string.Join("/", segments);

        // A trailing separator is significant in Watch(), where it represents all the files of a folder.
        if (isFolder && segments.Count > 0)
        {
            path += "/";
        }

        return true;
    }
}
