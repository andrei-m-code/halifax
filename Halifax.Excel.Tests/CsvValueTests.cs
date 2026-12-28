using System.Globalization;
using System.Text;

namespace Halifax.Excel.Tests;

public class CsvValueTests
{
    private class Row
    {
        public decimal Price { get; set; }
        public Guid Id { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly At { get; set; }
        public DateTimeOffset Sent { get; set; }
        public TimeSpan? Took { get; set; }
    }

    private record PositionalRow(Guid Id, DateOnly Day);

    private static async Task<T> ReadOne<T>(string csv, CultureInfo? culture = null)
    {
        var converter = new ExcelConverter<T>();
        if (culture != null) converter.CultureInfo = culture;
        return (await converter.ReadCsvAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv)))).Single();
    }

    [Test]
    public async Task Read_ReturnsWhatWriteWrote()
    {
        var row = new Row
        {
            Price = 1.5m, Id = Guid.NewGuid(), Day = new DateOnly(2026, 11, 24), At = new TimeOnly(9, 30),
            Sent = new DateTimeOffset(2026, 11, 24, 9, 30, 0, TimeSpan.FromHours(-5)), Took = new TimeSpan(1, 2, 3)
        };
        var stream = new MemoryStream();
        await new ExcelConverter<Row>().WriteCsvAsync(stream, [row]);

        var read = (await new ExcelConverter<Row>().ReadCsvAsync(stream)).Single();

        Assert.That((read.Price, read.Id, read.Day, read.At, read.Sent, read.Took),
            Is.EqualTo((row.Price, row.Id, row.Day, row.At, row.Sent, row.Took)));
    }

    [Test]
    public async Task Read_FillsPositionalRecords()
    {
        var id = Guid.NewGuid();
        Assert.That(await ReadOne<PositionalRow>($"Id,Day\n{id},2026-11-24\n"),
            Is.EqualTo(new PositionalRow(id, new DateOnly(2026, 11, 24))));
    }

    [Test]
    public async Task Read_StillSkipsValuesThatDoNotConvert()
    {
        var row = await ReadOne<Row>("Price,Id,Day,Took\n2,nope,,\n");

        Assert.That((row.Price, row.Id, row.Day, row.Took), Is.EqualTo((2m, Guid.Empty, default(DateOnly), (TimeSpan?)null)));
    }

    [Test]
    public async Task Read_UsesTheConverterCulture_NotTheThreadCulture()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            Assert.That((await ReadOne<Row>("Price\n1.5\n")).Price, Is.EqualTo(1.5m));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        Assert.That((await ReadOne<Row>("Price\n1,5\n", new CultureInfo("de-DE"))).Price, Is.EqualTo(1.5m));
    }
}
