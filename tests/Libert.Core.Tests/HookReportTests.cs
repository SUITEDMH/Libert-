using Libert.Core.Diagnostics;
using Xunit;

namespace Libert.Core.Tests;

/// <summary>
/// The report a test hook fills in: it has to be able to say no, and to say what
/// failed, otherwise a broken hook reads exactly like a working one.
/// </summary>
public sealed class HookReportTests
{
    [Fact]
    public void AnEmptyReport_Passes()
    {
        var report = new HookReport();

        Assert.True(report.Passed);
        Assert.Empty(report.Failures);
        Assert.Contains("0 vérification", report.Summary());
    }

    [Fact]
    public void EveryCheckIsCounted_HeldOrNot()
    {
        var report = new HookReport();

        Assert.True(report.Check(true, "premier"));
        Assert.False(report.Check(false, "deuxième"));

        Assert.Equal(2, report.Checks);
        Assert.False(report.Passed);
        Assert.Equal(["deuxième"], report.Failures);
    }

    [Fact]
    public void FailuresKeepTheirOrder()
    {
        var report = new HookReport();
        report.Check(false, "a");
        report.Check(true, "b");
        report.Check(false, "c");

        Assert.Equal(["a", "c"], report.Failures);
        Assert.Contains("2 en échec", report.Summary());
        Assert.Contains("a ; c", report.Summary());
    }

    [Fact]
    public void AnEmptyLabel_IsRefused()
        => Assert.Throws<ArgumentException>(() => new HookReport().Check(true, " "));
}
