namespace DriveTrack.Application.Abstractions.Outbound;

/// <summary>One object as the store lists it: enough to decide whether a sweep may reclaim it.</summary>
public sealed record StoredObject(string Key, DateTimeOffset LastModified);
