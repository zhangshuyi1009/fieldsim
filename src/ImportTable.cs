using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace FieldSim
{
    internal sealed class ImportRow
    {
        internal string Source;
        internal bool NumericAddress;
        internal readonly Dictionary<string,string> Fields = new Dictionary<string,string>();
        internal string this[string key]
        {
            get { string value; return Fields.TryGetValue(key,out value) ? value : ""; }
        }
        internal bool HasPoint
        {
            get { return this["点位名称"]!="" || this["地址"]!="" || this["存储区"]!="" || this["点位类型"]!="" || this["初始值"]!=""; }
        }
    }

    internal sealed class ImportTable
    {
        readonly string source;
        readonly List<ImportRow> rows;
        Dictionary<int,string> columns;
        internal ImportTable(string source,List<ImportRow> rows) { this.source=source; this.rows=rows; }

        static string Header(string text)
        {
            string key=text.Trim().Replace(" ","").ToUpperInvariant();
            switch(key)
            {
                case "设备": case "设备名": case "DEVICE": return "设备名称";
                case "协议": case "PROTOCOL": return "通信协议";
                case "IP": case "IP地址": case "设备IP地址": return "设备IP";
                case "TCP端口": case "PORT": return "端口";
                case "站号": case "节点号": case "服务端节点号": case "UNITID": case "插槽": case "槽号": return "站号/节点/槽";
                case "点名": case "点位名": case "ITEMID": case "变量名": return "点位名称";
                case "类型": case "数据类型": return "点位类型";
                case "区域": case "数据区": return "存储区";
                case "点位地址": case "数据地址": return "地址";
                case "初值": return "初始值";
                default: return key;
            }
        }
        void Accept(int line,Dictionary<int,string> values,HashSet<int> numeric)
        {
            if(values.Count==0)return;
            string where=source+" 第 "+line+" 行";
            if(columns==null)
            {
                var map=values.ToDictionary(pair=>pair.Key,pair=>Header(pair.Value));
                if(!map.ContainsValue("设备名称") && !map.ContainsValue("地址组"))return;
                if(!map.ContainsValue("通信协议") && !map.ContainsValue("点位名称") && !map.ContainsValue("地址组"))
                    throw new InvalidDataException(where+" 缺少通信协议或点位名称列。");
                if(map.Values.Distinct().Count()!=map.Count)throw new InvalidDataException(where+" 表头重复。");
                columns=map;
                return;
            }
            var row=new ImportRow { Source=where };
            foreach(var cell in values)
            {
                string name;
                if(!columns.TryGetValue(cell.Key,out name))
                    throw new InvalidDataException(where+" 存在没有表头的数据，请检查分隔符和列名。");
                row.Fields.Add(name,cell.Value.Trim());
                if(name=="地址" && numeric!=null && numeric.Contains(cell.Key))row.NumericAddress=true;
            }
            if(rows.Count>=100000)throw new InvalidDataException("单次最多导入 100000 行，请分批操作。");
            rows.Add(row);
        }

        internal static void Read(string path,List<ImportRow> rows)
        {
            string file=Path.GetFileName(path);
            int before=rows.Count;
            switch(Path.GetExtension(path).ToLowerInvariant())
            {
                case ".xlsx": ReadBook(path,rows); break;
                case ".csv": case ".tsv": new ImportTable(file,rows).ReadDelimited(path); break;
                default: throw new InvalidDataException("请使用 .xlsx、.csv、.tsv 或 FieldSim 设备 XML 文件。");
            }
            if(rows.Count==before)throw new InvalidDataException(file+" 未找到数据。请保留模板表头并至少填写一行设备或点位。");
        }
        void ReadDelimited(string path)
        {
            string text;
            try { text=File.ReadAllText(path,new UTF8Encoding(false,true)); }
            catch(DecoderFallbackException) { text=File.ReadAllText(path,Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback)); }
            using(var parser=new TextFieldParser(new StringReader(text)))
            {
                string first=parser.PeekChars(2048)??"";
                parser.SetDelimiters(first.Contains("\t")?"\t":first.Contains(",")?",":";");
                parser.HasFieldsEnclosedInQuotes=true;
                while(!parser.EndOfData)
                {
                    int line=(int)parser.LineNumber;
                    string[] fields;
                    try { fields=parser.ReadFields(); }
                    catch(MalformedLineException) { throw new InvalidDataException(source+" 第 "+parser.ErrorLineNumber+" 行的引号或分隔符有误。"); }
                    if(fields==null)break;
                    var values=new Dictionary<int,string>();
                    for(int i=0;i<fields.Length;i++)if(!String.IsNullOrWhiteSpace(fields[i]))values.Add(i,fields[i]);
                    Accept(line,values,null);
                }
            }
            CheckHeader();
        }
        void CheckHeader()
        {
            if(columns==null)throw new InvalidDataException(source+" 无法识别表头。请使用模板中的设备名称、通信协议或点位名称等列名。");
        }
        static XmlReader Reader(ZipArchiveEntry part)
        {
            if(part==null)throw new InvalidDataException("工作簿缺少数据文件，请用 Excel 另存为 .xlsx。");
            return XmlReader.Create(part.Open(),new XmlReaderSettings {
                CloseInput=true, DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=48000000
            });
        }
        static IEnumerable<XElement> Elements(ZipArchiveEntry part,string name)
        {
            using(var reader=Reader(part))
            {
                reader.MoveToContent();
                while(!reader.EOF)
                {
                    if(reader.NodeType==XmlNodeType.Element && reader.LocalName==name)
                        yield return (XElement)XNode.ReadFrom(reader);
                    else reader.Read();
                }
            }
        }
        static string TextRuns(XElement el)
        {
            return String.Concat(el.Descendants().Where(x=>x.Name.LocalName=="t" && x.Parent.Name.LocalName!="rPh").Select(x=>x.Value));
        }
        static void ReadBook(string path,List<ImportRow> rows)
        {
            using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            using(var book=new ZipArchive(stream,ZipArchiveMode.Read))
            {
                if(book.Entries.Sum(e=>e.Length)>64000000)throw new InvalidDataException("解压后表格超过 64 MB，请分批导入。");
                var strings=new List<string>();
                var part=book.GetEntry("xl/sharedStrings.xml");
                if(part!=null)strings.AddRange(Elements(part,"si").Select(TextRuns));
                var links=Elements(book.GetEntry("xl/_rels/workbook.xml.rels"),"Relationship")
                    .Where(e=>((string)e.Attribute("Type")??"").EndsWith("/worksheet"))
                    .ToDictionary(e=>(string)e.Attribute("Id"),e=>(string)e.Attribute("Target"));
                foreach(var sheet in Elements(book.GetEntry("xl/workbook.xml"),"sheet"))
                {
                    string name=(string)sheet.Attribute("name");
                    string id=sheet.Attributes().First(a=>a.Name.LocalName=="id").Value;
                    string target;
                    if(!links.TryGetValue(id,out target))continue;
                    string file=target.StartsWith("/")?target.Substring(1):"xl/"+target;
                    var table=new ImportTable(Path.GetFileName(path)+" / "+name,rows);
                    int line=0;
                    bool content=false;
                    foreach(var row in Elements(book.GetEntry(file),"row"))
                    {
                        line=(int?)row.Attribute("r")??line+1;
                        var values=new Dictionary<int,string>();
                        var numeric=new HashSet<int>();
                        int col=0;
                        foreach(var cell in row.Elements().Where(e=>e.Name.LocalName=="c"))
                        {
                            string address=(string)cell.Attribute("r");
                            if(!String.IsNullOrEmpty(address))
                            {
                                col=0;
                                foreach(char letter in address.TakeWhile(c=>c>='A'&&c<='Z'))col=checked(col*26+letter-'A'+1);
                            }
                            else col++;
                            string type=(string)cell.Attribute("t")??"n";
                            XNamespace ns=cell.Name.Namespace;
                            if(cell.Element(ns+"f")!=null || type=="e")
                                throw new InvalidDataException(table.source+" 第 "+line+" 行 "+address+" 为公式或错误值，请粘贴为值后导入。");
                            string value=type=="inlineStr"?TextRuns(cell):(string)cell.Element(ns+"v");
                            if(String.IsNullOrWhiteSpace(value))continue;
                            if(type=="s")value=strings[Int32.Parse(value)];
                            if(type=="n")numeric.Add(col);
                            if(!String.IsNullOrWhiteSpace(value))values.Add(col,value);
                        }
                        if(values.Count>0)content=true;
                        table.Accept(line,values,numeric);
                    }
                    if(content)table.CheckHeader();
                }
            }
        }
    }
}
