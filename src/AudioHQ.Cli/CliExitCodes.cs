namespace AudioHQ.Cli;


/// <summary>Process exit codes so scripts can tell usage errors from runtime failures.</summary>
public static class CliExitCodes
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Usage = 2;
}
