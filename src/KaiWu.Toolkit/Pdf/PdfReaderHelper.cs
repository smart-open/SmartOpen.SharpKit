using System;
using System.Collections.Generic;
using System.IO;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.parser;

namespace KaiWu.Toolkit.Pdf
{
/// <summary>PDF 文档基础信息（<see cref="PdfReaderHelper.GetInfo"/> 返回值）。</summary>
public sealed class PdfFileInfo
{
    /// <summary>页数。</summary>
    public int PageCount { get; internal set; }

    /// <summary>PDF 版本（如 "1.4"、"1.7"）。</summary>
    public string Version { get; internal set; } = string.Empty;

    /// <summary>标题（元数据，可空）。</summary>
    public string? Title { get; internal set; }

    /// <summary>作者（元数据，可空）。</summary>
    public string? Author { get; internal set; }

    /// <summary>主题（元数据，可空）。</summary>
    public string? Subject { get; internal set; }

    /// <summary>关键词（元数据，可空）。</summary>
    public string? Keywords { get; internal set; }

    /// <summary>创建工具（元数据，可空）。</summary>
    public string? Creator { get; internal set; }

    /// <summary>是否加密文档。</summary>
    public bool IsEncrypted { get; internal set; }
}

/// <summary>
/// PDF 读取辅助（基于 iTextSharp 5.5.13，LGPL 2.1）：基础信息、文本提取（含中文，要求字体内嵌
/// ToUnicode 映射——本库 <see cref="PdfWriterHelper"/> 产出的位图页 PDF 无文本层，
/// 文本提取适用于原生生成的 PDF/第三方可检索 PDF）。
/// </summary>
public static class PdfReaderHelper
{
    /// <summary>读取 PDF 基础信息（页数/版本/元数据）。失败抛异常：
    /// 路径为空抛 <see cref="ArgumentException"/>、文件不存在抛 <see cref="FileNotFoundException"/>、
    /// 格式非法/损坏抛 iTextSharp 的 <c>InvalidPdfException</c> 系、加密文档抛 <c>BadPasswordException</c> 系；
    /// 非抛语义见 <see cref="TryGetInfo"/>。</summary>
    public static PdfFileInfo GetInfo(string path)
    {
        using var reader = OpenReader(path);
        var info = new PdfFileInfo
        {
            PageCount = reader.NumberOfPages,
            Version = $"1.{reader.PdfVersion}",
            IsEncrypted = reader.IsEncrypted()
        };
        if (reader.Info != null)
        {
            info.Title = reader.Info.TryGetValue("Title", out var title) ? title : null;
            info.Author = reader.Info.TryGetValue("Author", out var author) ? author : null;
            info.Subject = reader.Info.TryGetValue("Subject", out var subject) ? subject : null;
            info.Keywords = reader.Info.TryGetValue("Keywords", out var keywords) ? keywords : null;
            info.Creator = reader.Info.TryGetValue("Creator", out var creator) ? creator : null;
        }
        return info;
    }

    /// <summary>Try 语义读取 PDF 基础信息：文件不存在/格式非法/解密失败返回 false（原因写 Trace），不抛异常。</summary>
    public static bool TryGetInfo(string path, out PdfFileInfo? info)
    {
        try
        {
            info = GetInfo(path);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"PDF 信息读取失败：{path}，{ex.Message}", "KaiWu.Pdf");
            info = null;
            return false;
        }
    }

    /// <summary>提取指定页文本（页码 1 起算）；空页/图片页返回空串。失败抛异常，异常口径同 <see cref="GetInfo"/>；
    /// 页码越界抛 <see cref="ArgumentOutOfRangeException"/>；非抛语义见 <see cref="TryExtractPageText"/>。</summary>
    public static string ExtractPageText(string path, int pageNumber)
    {
        using var reader = OpenReader(path);
        if (pageNumber < 1 || pageNumber > reader.NumberOfPages)
            throw new ArgumentOutOfRangeException(nameof(pageNumber), pageNumber,
                $"页码必须在 1~{reader.NumberOfPages} 之间。");
        return PdfTextExtractor.GetTextFromPage(reader, pageNumber, new LocationTextExtractionStrategy());
    }

    /// <summary>Try 语义提取指定页文本：文件不存在/格式非法/解密失败/页码越界返回 false（原因写 Trace），不抛异常。</summary>
    public static bool TryExtractPageText(string path, int pageNumber, out string text)
    {
        try
        {
            text = ExtractPageText(path, pageNumber);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"PDF 文本提取失败：{path} 第 {pageNumber} 页，{ex.Message}", "KaiWu.Pdf");
            text = string.Empty;
            return false;
        }
    }

    /// <summary>提取全部页文本（页间以换行连接）。</summary>
    public static string ExtractAllText(string path) => string.Join(Environment.NewLine, ExtractPageTexts(path));

    /// <summary>按页提取文本（返回列表下标 0 对应第 1 页）。</summary>
    public static List<string> ExtractPageTexts(string path)
    {
        using var reader = OpenReader(path);
        var pages = new List<string>(reader.NumberOfPages);
        for (var i = 1; i <= reader.NumberOfPages; i++)
            pages.Add(PdfTextExtractor.GetTextFromPage(reader, i, new LocationTextExtractionStrategy()));
        return pages;
    }

    /// <summary>Try 语义提取全部文本：文件不存在/格式非法/解密失败返回 false（原因写 Trace），不抛异常。</summary>
    public static bool TryExtractAllText(string path, out string text)
    {
        try
        {
            text = ExtractAllText(path);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"PDF 文本提取失败：{path}，{ex.Message}", "KaiWu.Pdf");
            text = string.Empty;
            return false;
        }
    }

    private static PdfReader OpenReader(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("PDF 路径不能为空。", nameof(path));
        if (!File.Exists(path)) throw new FileNotFoundException("PDF 文件不存在。", path);
        return new PdfReader(path);
    }
}
}
