namespace CustomTrigger.Infrastructure;

public sealed class ClockProvider
{
    private readonly string? _clockFile;

    public ClockProvider(string? clockFile)
    {
        _clockFile = clockFile;
    }

    public DateTimeOffset Now
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_clockFile) || !File.Exists(_clockFile))
            {
                return DateTimeOffset.Now;
            }
            try
            {
                string text = File.ReadAllText(_clockFile).Trim();
                return DateTimeOffset.TryParse(text, out DateTimeOffset parsed)
                    ? parsed.ToLocalTime()
                    : DateTimeOffset.Now;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return DateTimeOffset.Now;
            }
        }
    }
}
