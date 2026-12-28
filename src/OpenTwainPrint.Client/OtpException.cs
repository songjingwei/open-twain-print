namespace OpenTwainPrint.Client;

public sealed class OtpException : Exception
{
    public int Status { get; }
    public string Code { get; }

    public OtpException(int status, string code, string message)
        : base(message)
    {
        Status = status;
        Code = code;
    }

    public bool IsUnauthorized =>
        Status is 401 or 403 || Code is "auth.missing" or "auth.forbidden";
}
