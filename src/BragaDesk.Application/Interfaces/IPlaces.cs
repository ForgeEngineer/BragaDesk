using BragaDesk.Domain.Places;

namespace BragaDesk.Application.Interfaces;

/// <summary>Where places are, from files that come with the app. Never asks a service: no customer's address leaves this computer.</summary>
public interface IPlaces
{
    /// <summary>By the ZIP code when it is known, otherwise by city and state. Null when neither says where it is.</summary>
    GeoPoint? Find(string? zipCode, string? city, string? state);

    /// <summary>What the user typed as "Where you start from".</summary>
    StartingPoint FindStart(string? text);
}
