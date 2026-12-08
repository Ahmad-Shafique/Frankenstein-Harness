/// <summary>Creates and removes only one unique test-owned directory under the caller's temp root.</summary>
internal sealed class ContractTempDirectory : IDisposable
{
    public ContractTempDirectory(string prefix = "harness-contract-")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (!Directory.Exists(Path)) return;
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { Directory.Delete(Path, recursive: true); }
        catch (UnauthorizedAccessException) { Directory.Delete(Path, recursive: true); }
    }
}
