using System;
using Windows.UI;

namespace DiskMap.Services;

public sealed class TreemapPalette
{
    public bool Dark;
    public Color CanvasBg;
    public Color FolderFill;
    public Color HeaderText;
    public Color FileLabel;
    public Color TileStroke;
    public Color TooltipBg;
    public Color TooltipBorder;
    public Color TooltipTitle;
    public Color TooltipBody;
    public Color TooltipPath;
    public Color HoverBorder;
    public Color SelectBorder;
    public Color Accent;
    public Color FreeSpaceFill;   // 剩余空间占位（灰绿，区别于文件分类色）
    public Color FreeStroke;
    public Color FreeLabel;
    public Color[] CategoryColors;
    public Color[] FolderAccents;

    private static Color Rgb(uint rgb, byte alpha = 255)
        => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static TreemapPalette Create(bool dark)
    {
        if (dark)
        {
            return new TreemapPalette
            {
                Dark = true,
                CanvasBg = Rgb(0x161616),
                FolderFill = Rgb(0x1E1E1E),
                HeaderText = Rgb(0xF2F2F2),
                FileLabel = Rgb(0xFFFFFF, 225),
                TileStroke = Rgb(0x161616, 140),
                TooltipBg = Rgb(0x2B2B2B, 246),
                TooltipBorder = Rgb(0x5A5A5A),
                TooltipTitle = Rgb(0xFFFFFF),
                TooltipBody = Rgb(0xD6D6D6),
                TooltipPath = Rgb(0xA0A0A0),
                HoverBorder = Rgb(0xFFFFFF),
                SelectBorder = Rgb(0x60CDFF),
                Accent = Rgb(0x60CDFF),
                FreeSpaceFill = Rgb(0x3A4A3E),
                FreeStroke = Rgb(0x5C6F60),
                FreeLabel = Rgb(0xA9C4AE),
                CategoryColors = new[]
                {
                    Rgb(0x6A4CD4), // 视频
                    Rgb(0x52CDBB), // 图片
                    Rgb(0xE6A23C), // 音频
                    Rgb(0xD97757), // 压缩包
                    Rgb(0x74B4FF), // 代码
                    Rgb(0xE06C9F), // 文档
                    Rgb(0x9AA4B3), // 程序
                    Rgb(0x3C8C64), // 模型/数据
                    Rgb(0x414852), // 其他
                },
                FolderAccents = new[]
                {
                    Rgb(0x4C8DFF), Rgb(0x9B7BFF), Rgb(0x2FB8A6),
                    Rgb(0xE8A33D), Rgb(0xE06C9F), Rgb(0x52B788),
                },
            };
        }
        return new TreemapPalette
        {
            Dark = false,
            CanvasBg = Rgb(0xF2F2F2),
            FolderFill = Rgb(0xFFFFFF),
            HeaderText = Rgb(0x1A1A1A),
            FileLabel = Rgb(0xFFFFFF, 235),
            TileStroke = Rgb(0xF2F2F2, 160),
            TooltipBg = Rgb(0xFFFFFF, 250),
            TooltipBorder = Rgb(0xC8C8C8),
            TooltipTitle = Rgb(0x1A1A1A),
            TooltipBody = Rgb(0x3A3A3A),
            TooltipPath = Rgb(0x6A6A6A),
            HoverBorder = Rgb(0x1F1F1F),
            SelectBorder = Rgb(0x0067C0),
            Accent = Rgb(0x0067C0),
            FreeSpaceFill = Rgb(0xDDE8DF),
            FreeStroke = Rgb(0xB9CCBD),
            FreeLabel = Rgb(0x41614B),
            // 深浅模式使用同一套分类颜色，保留结构区分仅为后续可能的再分化
            CategoryColors = new[]
            {
                Rgb(0x6A4CD4),
                Rgb(0x52CDBB),
                Rgb(0xE6A23C),
                Rgb(0xD97757),
                Rgb(0x74B4FF),
                Rgb(0xE06C9F),
                Rgb(0x9AA4B3),
                Rgb(0x3C8C64),
                Rgb(0x414852),
            },
            FolderAccents = new[]
            {
                Rgb(0x2B6CD4), Rgb(0x7A5AE0), Rgb(0x0F8F80),
                Rgb(0xB77A12), Rgb(0xC0457F), Rgb(0x2F8F5E),
            },
        };
    }

    public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
}
