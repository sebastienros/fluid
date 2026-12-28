using Fluid.ViewEngine;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests.MvcViewEngine
{
    public sealed class FileProviderMapperTests : IDisposable
    {
        private const string Secret = "SECRET";

        private readonly string _root = Path.Combine(Path.GetTempPath(), "fluid-" + Guid.NewGuid().ToString("N"));
        private readonly PhysicalFileProvider _physicalFileProvider;
        private readonly FileProviderMapper _mapper;

        public FileProviderMapperTests()
        {
            AddFile("appsettings.json", Secret);
            AddFile("outside.liquid", Secret);
            AddFile("Tenants/tenant.liquid", Secret);
            AddFile("ViewsOther/other.liquid", Secret);
            AddFile("Views/Index.liquid", "index");
            AddFile("Views/Home/Index.liquid", "home");
            AddFile("Views/Shared/shared.liquid", "shared");
            AddFile("Views/Shared/_Layout.liquid", "[{% renderbody %}]");

            _physicalFileProvider = new PhysicalFileProvider(_root);
            _mapper = new FileProviderMapper(_physicalFileProvider, "Views");
        }

        public void Dispose()
        {
            _physicalFileProvider.Dispose();
            Directory.Delete(_root, recursive: true);
        }

        private void AddFile(string path, string content)
        {
            var fullPath = Path.Combine(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, content);
        }

        /// <summary>
        /// Paths that leave the "Views" folder, with both separators since <c>\</c> is only one of them on Windows.
        /// </summary>
        public static TheoryData<string> EscapingPaths => new()
        {
            "..",
            "../",
            "../appsettings.json",
            "..\\appsettings.json",
            "/../appsettings.json",
            "\\..\\appsettings.json",
            "//..//appsettings.json",
            "./../appsettings.json",
            ".\\..\\appsettings.json",
            "Home/../../appsettings.json",
            "Home\\..\\..\\appsettings.json",
            "Home/..\\../appsettings.json",
            "Home//..//..//appsettings.json",
            "missing/../../appsettings.json",
            "../ViewsOther/other.liquid",
            "..\\ViewsOther\\other.liquid",
            "../Tenants",
            "../Tenants/tenant.liquid",
            "../../appsettings.json",
            "../../Views/Index.liquid",
            "../../../../../../../../../../etc/hosts",
            // Windows ignores trailing dots and spaces, which could turn these into a parent folder.
            ".. /appsettings.json",
            "Home/.. /.. /appsettings.json",
            "...",
            ".. ",
            ".. .",
        };

        [Theory]
        [MemberData(nameof(EscapingPaths))]
        public void ShouldNotForwardPathsLeavingTheMappedFolder(string path)
        {
            var fileProvider = new RecordingFileProvider();
            var mapper = new FileProviderMapper(fileProvider, "Views");

            var fileInfo = mapper.GetFileInfo(path);
            Assert.False(fileInfo.Exists);
            Assert.Equal(path, fileInfo.Name);

            var directoryContents = mapper.GetDirectoryContents(path);
            Assert.False(directoryContents.Exists);
            Assert.Empty(directoryContents);

            Assert.Same(NullChangeToken.Singleton, mapper.Watch(path));

            Assert.Empty(fileProvider.Paths);
        }

        [Theory]
        [MemberData(nameof(EscapingPaths))]
        public void ShouldNotReadFilesOutsideOfTheMappedFolder(string path)
        {
            Assert.False(_mapper.GetFileInfo(path).Exists);
            Assert.False(_mapper.GetDirectoryContents(path).Exists);
            Assert.Same(NullChangeToken.Singleton, _mapper.Watch(path));
        }

        [Theory]
        [InlineData("../**/*.json")]
        [InlineData("..\\**\\*.json")]
        [InlineData("**/../../*.json")]
        [InlineData("Home/../../**/*")]
        [InlineData("../*")]
        public void ShouldNotWatchPatternsLeavingTheMappedFolder(string filter)
        {
            var fileProvider = new RecordingFileProvider();

            Assert.Same(NullChangeToken.Singleton, new FileProviderMapper(fileProvider, "Views").Watch(filter));
            Assert.Empty(fileProvider.Paths);

            Assert.Same(NullChangeToken.Singleton, _mapper.Watch(filter));
        }

        [Theory]
        [InlineData("Views", "Index.liquid", "Views/Index.liquid")]
        [InlineData("Views", "/Shared/shared.liquid", "Views/Shared/shared.liquid")]
        [InlineData("Views", "\\Shared\\shared.liquid", "Views/Shared/shared.liquid")]
        [InlineData("Views", "Shared//shared.liquid", "Views/Shared/shared.liquid")]
        [InlineData("Views", "./Shared/./shared.liquid", "Views/Shared/shared.liquid")]
        [InlineData("Views", "Home/../Shared/shared.liquid", "Views/Shared/shared.liquid")]
        [InlineData("Views", "Home\\..\\Shared\\shared.liquid", "Views/Shared/shared.liquid")]
        [InlineData("Views", "../Views/Index.liquid", "Views/Index.liquid")]
        [InlineData("Views", "Home/..file.liquid", "Views/Home/..file.liquid")]
        [InlineData("Views", ".hidden/file.liquid", "Views/.hidden/file.liquid")]
        // A path that looks absolute is still relative to the mapped folder.
        [InlineData("Views", "C:\\Windows\\win.ini", "Views/C:/Windows/win.ini")]
        [InlineData("Views", "\\\\server\\share\\file", "Views/server/share/file")]
        // The mapped folder itself.
        [InlineData("Views", null, "Views/")]
        [InlineData("Views", "", "Views/")]
        [InlineData("Views", "/", "Views/")]
        [InlineData("Views", "Home/..", "Views/")]
        // A trailing separator identifies a folder when watching files.
        [InlineData("Views", "Home/", "Views/Home/")]
        [InlineData("Views", "Home\\", "Views/Home/")]
        [InlineData("Views", "**/*.liquid", "Views/**/*.liquid")]
        [InlineData("Views", "/**/*.liquid", "Views/**/*.liquid")]
        // The mapped folder can be nested, and end with any separator.
        [InlineData("Views/", "Index.liquid", "Views/Index.liquid")]
        [InlineData("Views\\", "Index.liquid", "Views/Index.liquid")]
        [InlineData("/Views", "Index.liquid", "/Views/Index.liquid")]
        [InlineData("./Views", "Index.liquid", "Views/Index.liquid")]
        [InlineData("Areas/Admin/Views", "Home/../Index.liquid", "Areas/Admin/Views/Index.liquid")]
        [InlineData("Areas\\Admin\\Views\\", "Index.liquid", "Areas/Admin/Views/Index.liquid")]
        [InlineData("", "Index.liquid", "/Index.liquid")]
        [InlineData("", "", "/")]
        public void ShouldForwardPathsInsideTheMappedFolder(string mappedFolder, string path, string expected)
        {
            var fileProvider = new RecordingFileProvider();
            var mapper = new FileProviderMapper(fileProvider, mappedFolder);

            mapper.GetFileInfo(path);
            mapper.GetDirectoryContents(path);
            mapper.Watch(path);

            Assert.Equal([expected, expected, expected], fileProvider.Paths);
        }

        [Theory]
        [InlineData("Areas/Admin/Views", "../secret.liquid")]
        [InlineData("Areas/Admin/Views", "../../secret.liquid")]
        [InlineData("Areas/Admin/Views", "../../Other/Views/secret.liquid")]
        [InlineData("Areas/Admin/Views", "../Views2/secret.liquid")]
        [InlineData("Areas\\Admin\\Views\\", "..\\secret.liquid")]
        [InlineData("Views/", "../secret.liquid")]
        [InlineData("Views\\", "../secret.liquid")]
        [InlineData("/Views", "../secret.liquid")]
        [InlineData("", "../secret.liquid")]
        [InlineData("Areas/../Views", "../secret.liquid")]
        [InlineData("Areas/../Views", "../../Views/secret.liquid")]
        public void ShouldNotLeaveNestedMappedFolders(string mappedFolder, string path)
        {
            var fileProvider = new RecordingFileProvider();

            Assert.False(new FileProviderMapper(fileProvider, mappedFolder).GetFileInfo(path).Exists);
            Assert.Empty(fileProvider.Paths);
        }

        [Theory]
        [InlineData("Index.liquid", "index")]
        [InlineData("/Index.liquid", "index")]
        [InlineData("Home/Index.liquid", "home")]
        [InlineData("Home\\Index.liquid", "home")]
        [InlineData("Home/../Shared/shared.liquid", "shared")]
        [InlineData("Home\\..\\Shared\\shared.liquid", "shared")]
        public void ShouldReadFilesInsideTheMappedFolder(string path, string expected)
        {
            using var reader = new StreamReader(_mapper.GetFileInfo(path).CreateReadStream());
            Assert.Equal(expected, reader.ReadToEnd());
        }

        [Theory]
        [InlineData("")]
        [InlineData("/")]
        [InlineData("Home/..")]
        public void ShouldListTheMappedFolder(string path)
        {
            var names = _mapper.GetDirectoryContents(path).Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal);

            Assert.Equal(["Home", "Index.liquid", "Shared"], names);
        }

        [Theory]
        [InlineData("**/*.liquid")]
        [InlineData("Home/Index.liquid")]
        [InlineData("Home/")]
        public void ShouldWatchTheMappedFolder(string filter)
        {
            Assert.NotSame(NullChangeToken.Singleton, _mapper.Watch(filter));
        }

        [Theory]
        [InlineData("{% include '../appsettings.json' %}")]
        [InlineData("{% include 'Home/../../appsettings.json' %}")]
        [InlineData("{% include '..\\appsettings.json' %}")]
        [InlineData("{% include '../outside' %}")]
        [InlineData("{% render '../appsettings.json' %}")]
        [InlineData("{% render '/../appsettings.json' %}")]
        [InlineData("{% render '../outside' %}")]
        public async Task ViewsShouldNotIncludeFilesOutsideOfTheMappedFolder(string source)
        {
            AddFile("Views/Main.liquid", source);

            await Assert.ThrowsAsync<FileNotFoundException>(() => RenderViewAsync("Main.liquid"));
        }

        // Partials, layouts and views that are not found are rendered as empty templates.

        [Theory]
        [InlineData("{% partial '../outside' %}")]
        [InlineData("{% partial '../ViewsOther/other' %}")]
        [InlineData("{% layout '../appsettings.json' %}")]
        [InlineData("{% layout '../outside' %}")]
        [InlineData("{% layout '../outside.liquid' %}")]
        public async Task ViewsShouldNotRenderFilesOutsideOfTheMappedFolder(string source)
        {
            AddFile("Views/Main.liquid", source);

            Assert.Equal("", await RenderViewAsync("Main.liquid"));
        }

        [Theory]
        [InlineData("../appsettings.json")]
        [InlineData("../outside.liquid")]
        [InlineData("Home/../../outside.liquid")]
        public async Task ShouldNotRenderAViewOutsideOfTheMappedFolder(string path)
        {
            Assert.Equal("", await RenderViewAsync(path));
        }

        [Fact]
        public async Task ShouldNotRunViewStartsOutsideOfTheMappedFolder()
        {
            AddFile("_ViewStart.liquid", Secret);

            Assert.Equal("index", await RenderViewAsync("../Views/Index.liquid"));
        }

        [Theory]
        [InlineData("{% include 'Home/../Shared/shared' %}", "shared")]
        [InlineData("{% render 'Home/../Shared/shared' %}", "shared")]
        [InlineData("{% partial 'Home/../Shared/shared' %}", "shared")]
        [InlineData("{% layout '../Shared/_Layout.liquid' %}body", "[body]")]
        [InlineData("{% layout '_Layout' %}body", "[body]")]
        public async Task ViewsShouldRenderRelativePathsInsideTheMappedFolder(string source, string expected)
        {
            AddFile("Views/Home/Main.liquid", source);

            Assert.Equal(expected, await RenderViewAsync("Home/Main.liquid"));
        }

        private async Task<string> RenderViewAsync(string path)
        {
            var options = new FluidViewEngineOptions
            {
                PartialsFileProvider = _mapper,
                ViewsFileProvider = _mapper,
            };

            options.PartialsLocationFormats.Add("{0}" + Constants.ViewExtension);
            options.LayoutsLocationFormats.Add("/Shared/{0}" + Constants.ViewExtension);

            var renderer = new FluidViewRenderer(options);
            var writer = new StringWriter();
            await renderer.RenderViewAsync(writer, path, new TemplateContext(options.TemplateOptions));
            return writer.ToString();
        }

        private sealed class RecordingFileProvider : IFileProvider
        {
            public List<string> Paths { get; } = [];

            public IDirectoryContents GetDirectoryContents(string subpath)
            {
                Paths.Add(subpath);
                return NotFoundDirectoryContents.Singleton;
            }

            public IFileInfo GetFileInfo(string subpath)
            {
                Paths.Add(subpath);
                return new NotFoundFileInfo(subpath);
            }

            public IChangeToken Watch(string filter)
            {
                Paths.Add(filter);
                return NullChangeToken.Singleton;
            }
        }
    }
}
