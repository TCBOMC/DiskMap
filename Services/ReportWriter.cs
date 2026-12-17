using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DiskMap.Services;

public static class ReportWriter
{
    public const string TsvHeader = "pathfile\tsizebytes\tdisksizebytes\tisfile\n";

    public static void WriteTsv(ScanView view, string path)
    {
        var data = view.Data;
        var size = view.Size;
        var disk = view.Disk;
        var excl = view.Excluded;
        int count = view.Count;
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        using var sw = new StreamWriter(fs, new UTF8Encoding(false), 1 << 20);
        sw.NewLine = "\n";
        sw.Write(TsvHeader);
        var sb = new StringBuilder(1 << 16);
        for (int i = 0; i < count; i++)
        {
            if (excl[i] != 0) continue;
            sb.Append(data.GetPath(i));
            sb.Append('\t');
            sb.Append(size[i]);
            sb.Append('\t');
            sb.Append(disk[i]);
            sb.Append('\t');
            sb.Append(data.GetNode(i).IsDir ? "false" : "true");
            sb.Append('\n');
            if (sb.Length >= (1 << 16))
            {
                sw.Write(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 0) sw.Write(sb.ToString());
        sw.Flush();
    }

    public static void WriteCsv(ScanView view, string path)
    {
        var data = view.Data;
        var size = view.Size;
        var disk = view.Disk;
        var excl = view.Excluded;
        int count = view.Count;
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        using var sw = new StreamWriter(fs, new UTF8Encoding(true), 1 << 20);
        sw.NewLine = "\n";
        sw.Write("path,size_bytes,disk_size_bytes,type,folder\n");
        var sb = new StringBuilder(1 << 16);
        for (int i = 0; i < count; i++)
        {
            if (excl[i] != 0) continue;
            bool isDir = data.GetNode(i).IsDir;
            string p = data.GetPath(i);
            sb.Append('"').Append(p.Replace("\"", "\"\"")).Append("\",");
            sb.Append(size[i]).Append(',');
            sb.Append(disk[i]).Append(',');
            if (isDir)
            {
                sb.Append("folder,\"\"\n");
            }
            else
            {
                sb.Append("file,\"");
                int idx = p.LastIndexOf('\\');
                if (idx > 0) sb.Append(p, 0, idx).Append("\"");
                sb.Append("\"\n");
            }
            if (sb.Length >= (1 << 16))
            {
                sw.Write(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 0) sw.Write(sb.ToString());
        sw.Flush();
    }

    public static void WriteJson(ScanView view, string path, string target, string filter, double elapsedMs)
    {
        var data = view.Data;
        var size = view.Size;
        var disk = view.Disk;
        var excl = view.Excluded;
        int count = view.Count;
        int dirCount = 0;
        for (int i = 0; i < count; i++)
            if (data.GetNode(i).IsDir) dirCount++;
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        using var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = false, SkipValidation = true });
        w.WriteStartObject();
        w.WriteString("target", target);
        if (!string.IsNullOrEmpty(filter)) w.WriteString("filter", filter);
        w.WriteNumber("elapsed_ms", Math.Round(elapsedMs, 1));
        w.WriteBoolean("filtered", view.IsFiltered);
        w.WriteNumber("folders", (long)dirCount);
        w.WriteNumber("files", (long)(count - dirCount));
        w.WriteNumber("logical_bytes", view.TotalSize);
        w.WriteNumber("disk_bytes", view.TotalDisk);
        w.WriteString("generated_at", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"));
        w.WriteStartArray("folders");
        for (int i = 0; i < count; i++)
        {
            if (!data.GetNode(i).IsDir || excl[i] != 0) continue;
            w.WriteStartObject();
            w.WriteString("path", data.GetPath(i));
            w.WriteNumber("size", size[i]);
            w.WriteNumber("disk", disk[i]);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("files");
        for (int i = 0; i < count; i++)
        {
            if (data.GetNode(i).IsDir || excl[i] != 0) continue;
            w.WriteStartObject();
            w.WriteString("path", data.GetPath(i));
            w.WriteNumber("size", size[i]);
            w.WriteNumber("disk", disk[i]);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
    }
}
