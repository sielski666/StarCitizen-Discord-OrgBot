namespace OrgBot.Abstractions.Capabilities;

/// <summary>
/// A service one add-on offers to others (for example the treasury's wallet). Add-ons never reference each other;
/// they share an interface here instead, and ask the core for it with <see cref="IAddonServices.GetActive{T}"/>.
/// </summary>
public interface IAddonCapability
{
    /// <summary>The add-on providing it. The capability is unavailable while that add-on is switched off.</summary>
    string ProvidedBy { get; }
}

public interface IAddonServices
{
    /// <summary>The capability, or null if no installed add-on provides it or the provider is switched off.</summary>
    T? GetActive<T>() where T : class, IAddonCapability;

    /// <summary>Every provider of the capability whose add-on is switched on.</summary>
    IReadOnlyList<T> GetAllActive<T>() where T : class, IAddonCapability;
}
