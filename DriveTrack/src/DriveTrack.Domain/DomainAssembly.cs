namespace DriveTrack.Domain;

/// <summary>Marker the layering test resolves the Domain assembly through.</summary>
public static class DomainAssembly
{
    public static System.Reflection.Assembly Assembly => typeof(DomainAssembly).Assembly;
}
