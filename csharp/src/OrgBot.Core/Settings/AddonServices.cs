using OrgBot.Abstractions.Capabilities;
using OrgBot.Core.Modules;

namespace OrgBot.Core.Settings;

/// <summary>Hands out capabilities (like the treasury's wallet) only while the add-on providing them is switched on.</summary>
public sealed class AddonServices(IServiceProvider services, ModuleManager addons) : IAddonServices
{
    public T? GetActive<T>() where T : class, IAddonCapability =>
        services.GetServices<T>().FirstOrDefault(capability => addons.IsActive(capability.ProvidedBy));

    public IReadOnlyList<T> GetAllActive<T>() where T : class, IAddonCapability =>
        services.GetServices<T>().Where(capability => addons.IsActive(capability.ProvidedBy)).ToList();
}
