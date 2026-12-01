using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DriveTrack.Infrastructure.Persistence.Converters;

public sealed class UserIdConverter() : ValueConverter<UserId, int>(id => id.Value, value => new UserId(value));

public sealed class DriverIdConverter() : ValueConverter<DriverId, int>(id => id.Value, value => new DriverId(value));

public sealed class ClientIdConverter() : ValueConverter<ClientId, int>(id => id.Value, value => new ClientId(value));
