using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using Utils.Net.DNS;
using Utils.Net.DNS.RFC1035;
using Utils.Net.DNS.RFC4034;
using Utils.Net.DNS.RFC6844;
using Utils.Net.DNS.RFC7553;

namespace UtilsTest.Net;

[TestClass]
public class DNSTextParserTests
{
    [TestMethod]
    public void ParseZoneFile()
    {
        var lines = new List<string>
        {
            "example.com. 3600 IN A 192.0.2.1",
            "example.com. 3600 IN AAAA 2001:db8::1",
            "example.com. 3600 IN MX 10 mail.example.com.",
            "example.com. 3600 IN TXT \"hello world\""
        };
        var path = Path.GetTempFileName();
        File.WriteAllLines(path, lines);
        var records = DNSText.ParseFile(path);
        Assert.AreEqual(4, records.Count);
        Assert.IsInstanceOfType(records[0].RData, typeof(Address));
        Assert.AreEqual("192.0.2.1", ((Address)records[0].RData).IPAddress.ToString());
        Assert.IsInstanceOfType(records[1].RData, typeof(Address));
        Assert.AreEqual("2001:db8::1", ((Address)records[1].RData).IPAddress.ToString());
        Assert.IsInstanceOfType(records[2].RData, typeof(MX));
        Assert.AreEqual((ushort)10, ((MX)records[2].RData).Preference);
        Assert.AreEqual("mail.example.com.", ((MX)records[2].RData).Exchange.Value);
        Assert.IsInstanceOfType(records[3].RData, typeof(TXT));
        Assert.AreEqual("hello world", ((TXT)records[3].RData).Text);
    }

    [TestMethod]
    public void WriteZoneFile()
    {
        var header = new DNSHeader();
        var record = new DNSResponseRecord("example.com.", 3600, new TXT { Text = "hello world" });
        header.Responses.Add(record);
        var text = DNSText.Default.Write(header).Trim();
        Assert.AreEqual("example.com. 3600 IN TXT \"hello world\"", text);
    }

    [TestMethod]
    public void ParseAndWriteWKS()
    {
        var line = "services.example.com. 3600 IN WKS 192.0.2.1 6 AAE=";
        var rec = DNSText.ParseLine(line);
        Assert.IsInstanceOfType(rec.RData, typeof(WKS));
        var wks = (WKS)rec.RData;
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x01 }, wks.Bitmap);
        Assert.AreEqual((byte)6, wks.Protocol);
        Assert.AreEqual("192.0.2.1", wks.IPAddress.ToString());

        var header = new DNSHeader();
        header.Responses.Add(rec);
        var round = DNSText.Default.Write(header).Trim();
        Assert.AreEqual(line, round);
    }

    [TestMethod]
    public void ParseNullRecord()
    {
        var line = "null.example.com. 3600 IN NULL AQID"; // base64 for {1,2,3}
        var rec = DNSText.ParseLine(line);
        Assert.IsInstanceOfType(rec.RData, typeof(NULL));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, ((NULL)rec.RData).Datas);
    }

    [TestMethod]
    public void ParseMultiLineSOA()
    {
        var lines = new List<string>
        {
            "example.com. 3600 IN SOA ns.example.com. host.example.com. (",
            "    2021010101",
            "    7200",
            "    3600",
            "    1209600",
            "    3600 )",
            "example.com. 3600 IN A 192.0.2.1"
        };
        var path = Path.GetTempFileName();
        File.WriteAllLines(path, lines);
        var records = DNSText.ParseFile(path);
        Assert.AreEqual(2, records.Count);
        Assert.IsInstanceOfType(records[0].RData, typeof(SOA));
        var soa = (SOA)records[0].RData;
        Assert.AreEqual("ns.example.com.", soa.MName.Value);
        Assert.AreEqual("host.example.com.", soa.RName.Value);
        Assert.AreEqual((uint)2021010101, soa.Serial);
        Assert.AreEqual((uint)7200, soa.Refresh);
        Assert.AreEqual((uint)3600, soa.Retry);
        Assert.AreEqual((uint)1209600, soa.Expire);
        Assert.AreEqual((uint)3600, soa.Minimum);
    }

    [TestMethod]
    public void ParseSoaWithCommentsAcrossLines()
    {
        var lines = new List<string>
        {
            "example.com. 3600 IN SOA ns1.example.com. hostmaster.example.com. (",
            "    2023031501 ; serial",
            "    10800      ; refresh",
            "    3600       ; retry",
            "    604800     ; expire",
            "    3600       ; minimum",
            ")",
            "example.com. 3600 IN A 192.0.2.1"
        };
        var path = Path.GetTempFileName();
        File.WriteAllLines(path, lines);

        var records = DNSText.ParseFile(path);

        Assert.AreEqual(2, records.Count);
        Assert.IsInstanceOfType(records[0].RData, typeof(SOA));
        var soa = (SOA)records[0].RData;
        Assert.AreEqual(2023031501u, soa.Serial);
        Assert.AreEqual(10800u, soa.Refresh);
        Assert.AreEqual(3600u, soa.Retry);
        Assert.AreEqual(604800u, soa.Expire);
        Assert.AreEqual(3600u, soa.Minimum);
        Assert.IsInstanceOfType(records[1].RData, typeof(Address));
    }


    [TestMethod]
    public void ParseAdditionalRecords()
    {
        var lines = new List<string>
        {
            "example.com. 3600 IN DNSKEY 256 3 5 AQID",
            "example.com. 3600 IN DS 12345 5 SHA1 AQID",
            "example.com. 3600 IN CAA 0 issue letsencrypt.org",
            "example.com. 3600 IN URI 10 1 https://example.com"
        };
        var path = Path.GetTempFileName();
        File.WriteAllLines(path, lines);
        var records = DNSText.ParseFile(path);
        Assert.AreEqual(4, records.Count);
        Assert.IsInstanceOfType(records[0].RData, typeof(DNSKEY));
        Assert.IsInstanceOfType(records[1].RData, typeof(DS));
        Assert.IsInstanceOfType(records[2].RData, typeof(CAA));
        Assert.IsInstanceOfType(records[3].RData, typeof(URI));
    }
    [TestMethod]
    public void WriteRecordsToFile()
    {
        var header = new DNSHeader();
        header.Responses.Add(new DNSResponseRecord("example.com.", 3600, new TXT { Text = "hello" }));
        header.Responses.Add(new DNSResponseRecord("example.com.", 3600, new MX { Preference = 10, Exchange = new DNSDomainName("mail.example.com.") }));
        var writer = new DNSText();

        string content = writer.Write(header);
        var lines = content.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(2, lines.Length);
        Assert.AreEqual("example.com. 3600 IN TXT hello", lines[0]);
        Assert.AreEqual("example.com. 3600 IN MX 10 mail.example.com.", lines[1]);
    }

    [TestMethod]
    public void FileWriterImplementsInterface()
    {
        var header = new DNSHeader();
        header.Responses.Add(new DNSResponseRecord("example.com.", 3600, new TXT { Text = "hi" }));

        var writer = new DNSText();
        string content = writer.Write(header).TrimEnd();
        Assert.AreEqual("example.com. 3600 IN TXT hi", content);
    }

    /// <summary>
    /// Verifies that a line without a valid record yields the reason, while <see cref="DNSText.ParseLine"/> yields null.
    /// </summary>
    /// <param name="line">The line to parse.</param>
    /// <param name="expectedReason">A fragment expected in the error message.</param>
    [TestMethod]
    [DataRow("", "empty")]
    [DataRow("; only a comment", "comment")]
    [DataRow("example.com. 3600 IN A", "4 element(s)")]
    [DataRow("example.com. soon IN A 192.0.2.1", "'soon' is not a valid TTL")]
    public void ParseRecord_InvalidLine_ReturnsTheReason(string line, string expectedReason)
    {
        var result = DNSText.ParseRecord(line);

        Assert.IsTrue(result.IsError);
        StringAssert.Contains(result.Error, expectedReason);
        Assert.IsNull(DNSText.ParseLine(line));
    }

    /// <summary>
    /// Verifies that a valid line yields a successful result.
    /// </summary>
    [TestMethod]
    public void ParseRecord_ValidLine_ReturnsTheRecord()
    {
        var result = DNSText.ParseRecord("example.com. 3600 IN A 192.0.2.1 ; comment");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(3600u, result.Value.TTL);
        Assert.IsInstanceOfType(result.Value.RData, typeof(Address));
    }

    /// <summary>
    /// Verifies that an unknown DNS class throws, whether a line or a whole text is parsed.
    /// </summary>
    [TestMethod]
    public void Parse_UnknownClass_Throws()
    {
        const string line = "example.com. 3600 XX A 192.0.2.1";

        var exception = Assert.ThrowsExactly<FormatException>(() => DNSText.ParseLine(line));
        StringAssert.Contains(exception.Message, "'XX' is not a known DNS class");
        Assert.ThrowsExactly<FormatException>(() => DNSText.ParseRecord(line));
        Assert.ThrowsExactly<FormatException>(() => DNSText.ParseText(line));
    }
}
