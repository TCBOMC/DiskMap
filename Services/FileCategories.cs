using System;
using System.Collections.Generic;

namespace DiskMap.Services;

public static class FileCategories
{
    public const int Count = 9;

    public static readonly string[] Names =
    {
        "视频", "图片", "音频", "压缩包", "代码", "文档", "程序", "模型/数据", "其他"
    };

    private static readonly Dictionary<string, byte> ExtMap = BuildMap();

    private static Dictionary<string, byte> BuildMap()
    {
        var m = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        void Add(byte cat, string exts)
        {
            foreach (string e in exts.Split(' ', StringSplitOptions.RemoveEmptyEntries)) m[e] = cat;
        }
        Add(0, "mp4 mkv avi mov wmv flv rmvb rm ts m2ts m4v mpg mpeg webm vob 3gp mts divx f4v asf m2v ogv mxf");
        Add(1, "jpg jpeg png gif bmp webp tif tiff psd ai raw cr2 nef arw dng svg ico heic heif avif jfif tga");
        Add(2, "mp3 flac wav aac ogg m4a wma ape opus mid midi dsf dff aiff alac mka");
        Add(3, "zip rar 7z tar gz bz2 xz iso img vhd vhdx wim cab zst lz4 tgz tbz txz qcow2 vmdk");
        Add(4, "py pyc js mjs ts tsx jsx c cc cpp cxx h hpp cs java go rs rb php sh bat cmd ps1 json xml yaml yml toml html htm css scss less vue svelte sql cmake gradle ipynb");
        Add(5, "pdf doc docx xls xlsx ppt pptx txt md rtf epub mobi azw3 csv log ini cfg nfo srt ass ssa sub lrc jsonl");
        Add(6, "exe dll sys msi msp ocx drv com apk ipa deb rpm so dylib lib obj pdb class jar war");
        Add(7, "safetensors ckpt pt pth bin gguf onnx pb tflite model pkl npy npz h5 hdf5 db sqlite mdb dat pak uasset umap");
        return m;
    }

    public static byte Of(string name)
    {
        int dot = name.LastIndexOf('.');
        if (dot < 0 || dot == name.Length - 1) return 8;
        string ext = name.AsSpan(dot + 1).ToString();
        return ExtMap.TryGetValue(ext, out byte cat) ? cat : (byte)8;
    }

    public static string DisplayName(byte cat)
    {
        int index = cat < Count ? cat : 8;
        return L10n.Get(Names[index]);
    }
}
