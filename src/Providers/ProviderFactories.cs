using Harness.Core;

namespace Harness.Providers;

public sealed class DeepSeekFactory : IProviderFactory
{
    public string Id => "deepseek";
    public IReadOnlyList<string> RequiredPrivileges => [ExtensionPrivileges.Credentials];

    public IModelConnection Create(ProviderConnection configuration, ProviderFactoryContext context)
    {
        var credential = context.ReadCredential ?? throw new IOException("The DeepSeek provider needs the credentials privilege.");
        var password = credential(configuration.CredentialTarget);
        return new DeepSeekConnection(configuration.Id, context.Http, () => password);
    }
}

public sealed class ZaiFactory : IProviderFactory
{
    public string Id => "zai";
    public IReadOnlyList<string> RequiredPrivileges => [ExtensionPrivileges.Credentials];

    public IModelConnection Create(ProviderConnection configuration, ProviderFactoryContext context)
    {
        var credential = context.ReadCredential ?? throw new IOException("The Z.ai provider needs the credentials privilege.");
        var password = credential(configuration.CredentialTarget);
        return new ZaiConnection(configuration.Id, context.Http, () => password);
    }
}

public static class BuiltInProviderFactories
{
    public static ProviderFactories Registry()
    {
        var registry = new ProviderFactories();
        registry.Register(new DeepSeekFactory());
        registry.Register(new ZaiFactory());
        return registry;
    }
}
