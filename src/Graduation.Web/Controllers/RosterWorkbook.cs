using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Graduation.Application.Statistics;

namespace Graduation.Web.Controllers;

internal static class RosterWorkbook
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static byte[] Create(IReadOnlyList<UnmatchedStudent> students)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "[Content_Types].xml", new XDocument(
                new XElement(ContentTypes + "Types",
                    new XElement(ContentTypes + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                    new XElement(ContentTypes + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                    new XElement(ContentTypes + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                    new XElement(ContentTypes + "Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
            Add(archive, "_rels/.rels", new XDocument(
                new XElement(PackageRelationships + "Relationships",
                    new XElement(PackageRelationships + "Relationship", new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                        new XAttribute("Target", "xl/workbook.xml")))));
            Add(archive, "xl/workbook.xml", new XDocument(
                new XElement(Main + "workbook",
                    new XAttribute(XNamespace.Xmlns + "r", Relationships),
                    new XElement(Main + "sheets", new XElement(Main + "sheet",
                        new XAttribute("name", "未匹配名单"), new XAttribute("sheetId", 1), new XAttribute(Relationships + "id", "rId1"))))));
            Add(archive, "xl/_rels/workbook.xml.rels", new XDocument(
                new XElement(PackageRelationships + "Relationships",
                    new XElement(PackageRelationships + "Relationship", new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                        new XAttribute("Target", "worksheets/sheet1.xml")))));

            var rows = new List<XElement> { Row(1, ["学号", "姓名", "专业"]) };
            rows.AddRange(students.Select((student, index) => Row(index + 2,
                [student.StudentNo, student.DisplayName, student.Major])));
            Add(archive, "xl/worksheets/sheet1.xml", new XDocument(
                new XElement(Main + "worksheet", new XElement(Main + "sheetData", rows))));
        }
        return output.ToArray();
    }

    private static XElement Row(int number, IReadOnlyList<string> values) => new(Main + "row",
        new XAttribute("r", number), values.Select((value, index) => new XElement(Main + "c",
            new XAttribute("r", $"{(char)('A' + index)}{number}"), new XAttribute("t", "inlineStr"),
            new XElement(Main + "is", new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value)))));

    private static void Add(ZipArchive archive, string path, XDocument document)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        document.Save(writer);
    }
}
