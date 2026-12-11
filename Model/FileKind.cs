using System.IO;
using System.Text;
using System.Text.Json;

namespace RadoCAD.Model;

/// <summary>Какъв е файлът, подаден на „Отвори“ — по съдържанието (и разширението като подсказка).</summary>
public enum FileKind { Rcad, Dxf, Dwg, SolidWorks, Step, Stl, Iges, Empty, Unknown }

/// <summary>Резултат от опита да се прочете .rcad: документът или ясно съобщение на български.</summary>
public sealed record OpenResult(CadDocument? Doc, FileKind Kind, string? Message)
{
    public bool Ok => Doc != null;
    /// <summary>Файлът е DXF — може да се предложи вносът на DXF.</summary>
    public bool OfferDxfImport => Kind == FileKind.Dxf;
    /// <summary>0.56: файлът е STL — може да се предложи вносът на STL (тялото се добавя към текущия документ).</summary>
    public bool OfferStlImport => Kind == FileKind.Stl;
}

public static class FileSniffer
{
    public const string NotRcad = "Това не е файл на RadoCAD. За DXF ползвайте Файл → Отвори DXF, за STL — Файл → Внос на STL; за SolidWorks/DWG — изнесете като DXF.";

    /// <summary>Разпознава вида на файла по първите байтове; разширението решава само при неясно съдържание.</summary>
    public static FileKind Detect(byte[] bytes, string? fileName = null)
    {
        string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        int n = bytes.Length;
        if (n == 0) return FileKind.Empty;
        // binary STL: заглавието е произволно (дори „solid…“), затова първо точният размер 84 + 50·N
        if (ext == ".stl" && StlReader.IsBinary(bytes)) return FileKind.Stl;
        // DWG: „AC1012“, „AC1015“, „AC1032“…
        if (n >= 6 && bytes[0] == 'A' && bytes[1] == 'C' && bytes[2] == '1' && char.IsDigit((char)bytes[3])) return FileKind.Dwg;
        // OLE (стари SolidWorks .sldprt/.sldasm/.slddrw)
        if (n >= 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0)
            return FileKind.SolidWorks;
        string head = Head(bytes);
        string t = head.TrimStart('﻿', ' ', '\t', '\r', '\n');
        if (t.StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal)) return FileKind.Dxf;
        if (t.StartsWith("ISO-10303-21", StringComparison.Ordinal)) return FileKind.Step;
        if (t.StartsWith("{")) return FileKind.Rcad;
        if (LooksLikeDxf(t)) return FileKind.Dxf;
        return ext switch
        {
            ".dxf" => FileKind.Dxf,
            ".dwg" => FileKind.Dwg,
            ".sldprt" or ".sldasm" or ".slddrw" => FileKind.SolidWorks,
            ".step" or ".stp" => FileKind.Step,
            ".stl" => FileKind.Stl,
            ".igs" or ".iges" => FileKind.Iges,
            _ when t.StartsWith("solid", StringComparison.OrdinalIgnoreCase) => FileKind.Stl,
            _ => FileKind.Unknown,
        };
    }

    static string Head(byte[] bytes)
    {
        int len = Math.Min(bytes.Length, 4096);
        var sb = new StringBuilder(len);
        int start = len >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;   // UTF-8 BOM
        for (int i = start; i < len; i++)
        {
            byte b = bytes[i];
            sb.Append(b < 128 ? (char)b : '?');
        }
        return sb.ToString();
    }

    /// <summary>ASCII DXF: двойки „код / стойност“, започва с 0 / SECTION (или 999 коментар).</summary>
    static bool LooksLikeDxf(string t)
    {
        var lines = t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(8).ToList();
        for (int i = 0; i + 1 < lines.Count; i++)
            if (lines[i] == "0" && lines[i + 1] == "SECTION") return true;
        return false;
    }

    /// <summary>Описание на вида за съобщението.</summary>
    public static string Describe(FileKind k) => k switch
    {
        FileKind.Dxf => "Файлът е DXF чертеж.",
        FileKind.Dwg => "Файлът е AutoCAD DWG. Отворете го с Файл → Отвори DWG (нужен е ODA File Converter) или го изнесете като DXF.",
        FileKind.SolidWorks => "Файлът е от SolidWorks. Изнесете чертежа или детайла като DXF и го отворете с Файл → Отвори DXF.",
        FileKind.Step => "Файлът е STEP (3D модел от друга CAD програма) — RadoCAD не го чете. Изнесете изглед като DXF.",
        FileKind.Stl => "Файлът е STL (3D мрежа). Може да се внесе като тяло с Файл → Внос на STL.",
        FileKind.Iges => "Файлът е IGES (3D модел) — RadoCAD не го чете. Изнесете изглед като DXF.",
        FileKind.Empty => "Файлът е празен.",
        _ => "",
    };

    /// <summary>Чете .rcad от байтовете; за чужд или повреден файл връща ясно съобщение вместо грешката на JSON.</summary>
    public static OpenResult TryOpen(byte[] bytes, string? fileName = null)
    {
        var kind = Detect(bytes, fileName);
        if (kind != FileKind.Rcad)
        {
            string d = Describe(kind);
            return new OpenResult(null, kind, d.Length > 0 ? NotRcad + "\n\n" + d : NotRcad);
        }
        try
        {
            string json = new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');
            using (var jd = JsonDocument.Parse(json))
            {
                var root = jd.RootElement;
                // .rcad е JSON обект с поне „Entities“ или „Layers“ (или „Solids“, „Assembly“)
                bool ours = root.ValueKind == JsonValueKind.Object &&
                    root.EnumerateObject().Any(p => p.Name is "Version" or "Entities" or "Layers" or "Solids" or "Assembly" or "Features");
                if (!ours) return new OpenResult(null, FileKind.Unknown, NotRcad + "\n\nФайлът е JSON, но не е чертеж на RadoCAD.");
            }
            return new OpenResult(CadDocument.FromJson(json), FileKind.Rcad, null);
        }
        catch (JsonException ex)
        {
            return new OpenResult(null, FileKind.Rcad,
                "Файлът прилича на чертеж на RadoCAD, но е повреден или непълен и не може да бъде прочетен." +
                (ex.LineNumber is long ln ? $"\n(ред {ln + 1})" : "") +
                "\n\nАко програмата е била затворена внезапно, опитайте автоматично запазеното копие.");
        }
        catch (NotSupportedException)
        {
            return new OpenResult(null, FileKind.Rcad,
                "Файлът е от по-нова или непозната версия на RadoCAD и не може да бъде прочетен. Обновете програмата (Помощ → Провери за обновяване).");
        }
    }
}
