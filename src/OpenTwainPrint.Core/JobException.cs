namespace OpenTwainPrint.Core;

public sealed class JobException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }

    public JobException(int statusCode, string code, string message)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }
}
