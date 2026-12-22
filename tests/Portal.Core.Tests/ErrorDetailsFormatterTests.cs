using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ErrorDetailsFormatterTests
{
    [Fact]
    public void Format_includes_title_message_distinct_details_and_version()
    {
        string text = ErrorDetailsFormatter.Format(
            title: "The limit was not changed",
            message: "The change did not go through.",
            details: "InvalidOperationException: Backend busy",
            appVersion: "0.4.0");

        Assert.Contains("The limit was not changed", text);
        Assert.Contains("The change did not go through.", text);
        Assert.Contains("InvalidOperationException: Backend busy", text);
        Assert.Contains("0.4.0", text);
    }

    [Fact]
    public void Format_does_not_duplicate_details_already_present_in_message()
    {
        string text = ErrorDetailsFormatter.Format(
            title: null,
            message: "The change did not go through. Access denied.",
            details: "Access denied.");

        int first = text.IndexOf("Access denied.", StringComparison.Ordinal);
        int second = text.IndexOf("Access denied.", first + 1, StringComparison.Ordinal);
        Assert.True(first >= 0);
        Assert.Equal(-1, second);
    }

    [Fact]
    public void Format_returns_empty_when_all_inputs_blank()
    {
        Assert.Equal(string.Empty, ErrorDetailsFormatter.Format(" ", "  ", null, ""));
    }

    [Fact]
    public void ExceptionDetails_includes_type_and_message_without_stack_trace()
    {
        var ex = new InvalidOperationException("Device did not respond.");
        string details = ErrorDetailsFormatter.ExceptionDetails(ex);

        Assert.Equal("InvalidOperationException: Device did not respond.", details);
    }

    [Theory]
    [InlineData(ChargeStatusKind.StateFileUnusable, true)]
    [InlineData(ChargeStatusKind.ReadBackMismatch, true)]
    [InlineData(ChargeStatusKind.ReapplyFailed, true)]
    [InlineData(ChargeStatusKind.Unreadable, true)]
    [InlineData(ChargeStatusKind.On, false)]
    [InlineData(ChargeStatusKind.Off, false)]
    [InlineData(ChargeStatusKind.TopUp, false)]
    [InlineData(ChargeStatusKind.NoBattery, false)]
    public void IsErrorStatus_identifies_error_charge_status_kinds(ChargeStatusKind kind, bool expected)
    {
        Assert.Equal(expected, ErrorDetailsFormatter.IsErrorStatus(kind));
    }
}
