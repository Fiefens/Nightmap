using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Nightmap
{
    //reads one sheet out of an .xlsx, which is really just a zip full of xml
    //no library for it because the web version links these files too
    public static class ExcelSheet
    {
        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        //each row comes back as header -> text. blank cells just aren't in there
        public static List<Dictionary<string, string>> Read(string path, string sheetName, string firstHeader)
        {
            //ReadWrite so it still opens while the workbook is open in Excel
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);

            var strings = ReadSharedStrings(zip);
            var sheet = LoadXml(zip, FindSheet(zip, sheetName));

            var rows = new List<Dictionary<string, string>>();
            Dictionary<string, string> headers = null;

            foreach (var row in sheet.Descendants(Main + "row"))
            {
                var cells = new Dictionary<string, string>();
                foreach (var c in row.Elements(Main + "c"))
                {
                    string text = CellText(c, strings);
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    //"AB12" -> "AB"
                    cells[((string)c.Attribute("r")).TrimEnd("0123456789".ToCharArray())] = text.Trim();
                }

                //titles and notes sit above the table, skip down to the headers
                if (headers == null)
                {
                    if (cells.ContainsValue(firstHeader)) headers = cells;
                    continue;
                }

                var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var cell in cells)
                    if (headers.TryGetValue(cell.Key, out string header))
                        named[header] = cell.Value;
                rows.Add(named);
            }

            if (headers == null)
                throw new InvalidDataException($"No {firstHeader} column on the {sheetName} sheet");
            return rows;
        }

        //workbook.xml has the names, the rels file has where they actually live
        private static string FindSheet(ZipArchive zip, string sheetName)
        {
            string id = (string)LoadXml(zip, "xl/workbook.xml")
                .Descendants(Main + "sheet")
                .FirstOrDefault(s => (string)s.Attribute("name") == sheetName)
                ?.Attribute(Rel + "id");
            if (id == null) throw new InvalidDataException($"The workbook has no {sheetName} sheet");

            string target = (string)LoadXml(zip, "xl/_rels/workbook.xml.rels")
                .Root.Elements()
                .First(r => (string)r.Attribute("Id") == id)
                .Attribute("Target");
            return target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
        }

        private static string CellText(XElement c, List<string> strings)
        {
            string type = (string)c.Attribute("t");
            if (type == "inlineStr") return string.Concat(c.Descendants(Main + "t").Select(t => t.Value));

            string value = (string)c.Element(Main + "v");
            if (type == "s" && value != null) return strings[int.Parse(value, CultureInfo.InvariantCulture)];
            return value;
        }

        //excel keeps all text in one big list. the NGC sheet makes it huge so stream it
        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var strings = new List<string>();
            var entry = zip.GetEntry("xl/sharedStrings.xml");
            if (entry == null) return strings;

            using var stream = entry.Open();
            using var xml = XmlReader.Create(stream);
            var sb = new StringBuilder();
            bool inText = false, inPhonetic = false;

            while (xml.Read())
            {
                bool start = xml.NodeType == XmlNodeType.Element;
                bool end = xml.NodeType == XmlNodeType.EndElement;

                if (start && xml.LocalName == "si")
                {
                    sb.Clear();
                    if (xml.IsEmptyElement) strings.Add("");
                }
                else if (end && xml.LocalName == "si") strings.Add(sb.ToString());
                else if (xml.LocalName == "rPh") inPhonetic = start && !xml.IsEmptyElement;
                else if (xml.LocalName == "t") inText = start && !xml.IsEmptyElement;
                else if (inText && !inPhonetic) sb.Append(xml.Value);
            }

            return strings;
        }

        private static XDocument LoadXml(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"{name} is missing from the workbook");
            using var stream = entry.Open();
            return XDocument.Load(stream);
        }
    }
}
