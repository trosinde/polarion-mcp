namespace PolarionMcp.Core.Connections;

public enum ExpiryLevel
{
    Green,
    Yellow,
    Red,
    Grey,
}

/// <summary>Traffic light of a token (spec connections, "Token expiry status").</summary>
public sealed record ExpiryStatus(ExpiryLevel Level, string Text)
{
    public static ExpiryStatus For(Connection connection, DateOnly today)
    {
        if (connection.Unauthorized is not null)
        {
            return new(ExpiryLevel.Red, "expired");
        }

        if (connection.TokenExpires is not { } expires)
        {
            return new(ExpiryLevel.Grey, "expiry unknown");
        }

        var days = expires.DayNumber - today.DayNumber;
        if (days < 0)
        {
            return new(ExpiryLevel.Red, "expired");
        }

        var text = days switch
        {
            0 => "expires today",
            1 => "expires in 1 day",
            _ => $"expires in {days} days",
        };
        return new(days <= connection.ReminderDays ? ExpiryLevel.Yellow : ExpiryLevel.Green, text);
    }
}
