using RAC.Infrastructure;

// Never start application workers; use exactly the API's protected connection and permission checks.
try
{
    await RacSqlRuntimePermissionProbe.ValidateAsync(RacSqlConnectionSecret.ReadProtectedRuntime());
    Console.WriteLine("RAC_SQLCLIENT_PROTECTED_RUNTIME_OK");
    return 0;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message.Contains("permissions do not match", StringComparison.Ordinal)
        ? "RAC_SQLCLIENT_PERMISSION_REJECTED" : "RAC_SQLCLIENT_CONNECTION_REJECTED");
    return 1;
}