namespace DriveTrack.Application.Common;

/// <summary>Distinguishes an absent field from a present null in partial updates; Absent is default.</summary>
public readonly struct Optional<T> : IEquatable<Optional<T>>
{
    private readonly T _value;

    private Optional(T value)
    {
        _value = value;
        HasValue = true;
    }

    public static Optional<T> Absent => default;

    public bool HasValue { get; }

    public T Value => HasValue
        ? _value
        : throw new InvalidOperationException(
            "This Optional<" + typeof(T).Name + "> is absent; check HasValue, or call Or(...).");

    public static Optional<T> Present(T? value) => new(value!);

    public static bool operator ==(Optional<T> left, Optional<T> right) => left.Equals(right);

    public static bool operator !=(Optional<T> left, Optional<T> right) => !left.Equals(right);

    public T Or(T fallback) => HasValue ? _value : fallback;

    public bool Equals(Optional<T> other) =>
        HasValue == other.HasValue
        && (!HasValue || EqualityComparer<T>.Default.Equals(_value, other._value));

    public override bool Equals(object? obj) => obj is Optional<T> other && Equals(other);

    public override int GetHashCode() => HasValue
        ? HashCode.Combine(true, _value)
        : HashCode.Combine(false);
}
