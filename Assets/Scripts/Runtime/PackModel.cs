using System;
using System.IO;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Loading;
using UnityEngine;

namespace StarPlan
{
    internal static class PackModel
    {
        internal static async Task<GltfImport> LoadAsync(string path, string root, Transform parent, bool withAnimation)
        {
            var loader = await OpenAsync(path, root, withAnimation);
            try
            {
                if (!await loader.InstantiateMainSceneAsync(parent))
                    throw new InvalidDataException("无法载入 GLB — " + Path.GetFileName(path));
                return loader;
            }
            catch
            {
                loader.Dispose();
                throw;
            }
        }

        internal static async Task<GltfImport> OpenAsync(string path, string root, bool withAnimation)
        {
            byte[] bytes = await Task.Run(() => File.ReadAllBytes(path));
            var source = new Uri(Path.GetFullPath(path));
            var loader = new GltfImport(new PackDownloads(root));
            try
            {
                var settings = new ImportSettings
                {
                    AnimationMethod = withAnimation ? AnimationMethod.Legacy : AnimationMethod.None
                };
                if (!await loader.LoadGltfBinary(bytes, source, settings))
                    throw new InvalidDataException("无法读取 GLB — " + Path.GetFileName(path));
                return loader;
            }
            catch
            {
                loader.Dispose();
                throw;
            }
        }
        sealed class PackDownloads : IDownloadProvider
        {
            readonly string prefix;
            readonly StringComparison comparison;
            readonly DefaultDownloadProvider provider = new DefaultDownloadProvider();

            internal PackDownloads(string root)
            {
                prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            }

            internal bool Contains(Uri uri) => uri != null && uri.IsAbsoluteUri && uri.IsFile &&
                Path.GetFullPath(uri.LocalPath).StartsWith(prefix, comparison);

            public Task<IDownload> Request(Uri url) => Contains(url)
                ? provider.Request(url) : Task.FromResult<IDownload>(new OutsidePack());
            public Task<ITextureDownload> RequestTexture(Uri url, bool nonReadable) => Contains(url)
                ? provider.RequestTexture(url, nonReadable) : Task.FromResult<ITextureDownload>(new OutsidePack());
        }

        sealed class OutsidePack : ITextureDownload
        {
            public bool Success => false;
            public string Error => "GLB 引用了包外文件";
            public byte[] Data => null;
            public string Text => null;
            public bool? IsBinary => null;
            public Texture2D Texture => null;
            public void Dispose() { }
        }
    }
}