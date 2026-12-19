using System.Text;
using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterImprovementPeriodicReviewBoundedTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);
    private const string EmptyHistory = """{"schemaVersion":1,"revisoes":[]}""";

    [Fact]
    public void ExactLimitAndUtf8BomAreAcceptedButOversizeAndEmptyAreRejected()
    {
        var bytes = Encoding.UTF8.GetBytes(EmptyHistory.PadRight(1_048_576));
        using var exact = new MemoryStream(bytes);
        Assert.Empty(ImprovementPeriodicReviewHistory.ReadValidated(exact, Today).revisoes);
        using var withBom = new MemoryStream(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(EmptyHistory)).ToArray());
        Assert.Empty(ImprovementPeriodicReviewHistory.ReadValidated(withBom, Today).revisoes);
        using var oversized = new MemoryStream(new byte[1_048_577]);
        Assert.Throws<InvalidDataException>(() => ImprovementPeriodicReviewHistory.ReadValidated(oversized, Today));
        using var empty = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => ImprovementPeriodicReviewHistory.ReadValidated(empty, Today));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void RejectsReportedLengthDifferentFromActualBytes(int difference)
    {
        var bytes = Encoding.UTF8.GetBytes(EmptyHistory);
        using var changing = new ReportedLengthStream(bytes, bytes.Length + difference);
        Assert.Throws<InvalidDataException>(() => ImprovementPeriodicReviewHistory.ReadValidated(changing, Today));
    }

    [Fact]
    public void RejectsPartialStreamAndPreservesStrictJson()
    {
        using var partial = new MemoryStream(Encoding.UTF8.GetBytes(EmptyHistory));
        partial.Position = 1;
        Assert.Throws<ArgumentException>(() => ImprovementPeriodicReviewHistory.ReadValidated(partial, Today));
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes("""{"schemaVersion":1,"revisoes":[],"aprovado":true}"""));
        Assert.Throws<JsonException>(() => ImprovementPeriodicReviewHistory.ReadValidated(invalid, Today));
    }

    private sealed class ReportedLengthStream(byte[] bytes, long reported) : MemoryStream(bytes)
    {
        public override long Length => reported;
    }
}
