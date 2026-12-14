using PayLink.Reconciliation.Domain;

namespace PayLink.Tests.Reconciliation;

public class SettlementCsvParserTests
{
    [Fact]
    public void ValidFile_IsParsed()
    {
        var result = SettlementCsvParser.Parse("reference,amount,status,date\nPL-1,352.50,SUCCESS,2026-12-12\nPL-2,40.00,failed,2026-12-12\n");

        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Entries.Count);
        Assert.Equal(new SettlementEntry("PL-1", 352.50m, SettlementStatus.Success, new DateOnly(2026, 12, 12)), result.Entries[0]);
        Assert.Equal(SettlementStatus.Failed, result.Entries[1].Status);
    }

    [Fact]
    public void DateColumn_IsOptional()
    {
        var result = SettlementCsvParser.Parse("reference,amount,status\r\nPL-1,10.00,SUCCESS\r\n");

        Assert.Empty(result.Errors);
        Assert.Null(result.Entries.Single().TransactionDate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void EmptyFile_IsAnError(string? csv)
    {
        Assert.NotEmpty(SettlementCsvParser.Parse(csv).Errors);
    }

    [Fact]
    public void HeaderOnly_IsAnError()
    {
        Assert.NotEmpty(SettlementCsvParser.Parse("reference,amount,status\n").Errors);
    }

    [Fact]
    public void MissingColumns_IsAnError()
    {
        Assert.NotEmpty(SettlementCsvParser.Parse("ref,total\nPL-1,10\n").Errors);
    }

    [Theory]
    [InlineData("PL-1,abc,SUCCESS")]
    [InlineData("PL-1,-5.00,SUCCESS")]
    [InlineData("PL-1,10.123,SUCCESS")]
    [InlineData("PL-1,10.00,MAYBE")]
    [InlineData(",10.00,SUCCESS")]
    public void BadRows_AreErrors(string row)
    {
        var result = SettlementCsvParser.Parse("reference,amount,status\n" + row + "\n");

        Assert.NotEmpty(result.Errors);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public void DuplicateReference_IsAnError()
    {
        var result = SettlementCsvParser.Parse("reference,amount,status\nPL-1,10.00,SUCCESS\nPL-1,10.00,SUCCESS\n");

        Assert.NotEmpty(result.Errors);
    }
}
