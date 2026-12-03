using Tiler.Config;

namespace Tiler.Tests.Config;

/// <summary>
/// In-memory stand-in for GSettings: only what was written is stored, so every unset key falls
/// through to the config layer's own defaults. <see cref="Corrupt"/> marks keys whose stored value
/// cannot be read, which a real backend reports the same way — an exception out of the store.
/// </summary>
internal sealed class FakeGSettings : IGSettings
{
    public Dictionary<string, object> Values { get; } = [];

    public HashSet<string> Corrupt { get; } = [];

    public bool SchemaInstalled { get; set; } = true;

    public event Action<string>? KeyChanged;

    public string GetString(string key) => Get<string>(key);

    public string[] GetStrv(string key) => Get<string[]>(key);

    public bool GetBoolean(string key) => Get<bool>(key);

    public void SetString(string key, string value) => Write(key, value);

    public void SetStrv(string key, string[] values) => Write(key, values);

    public void SetBoolean(string key, bool value) => Write(key, value);

    // The real store emits `changed` after every write; raising here keeps the notification path
    // testable without a session bus.
    private void Write(string key, object value)
    {
        Values[key] = value;
        KeyChanged?.Invoke(key);
    }

    private T Get<T>(string key)
    {
        if (Corrupt.Contains(key))
        {
            throw new InvalidOperationException($"cannot read a {typeof(T).Name} from {key}");
        }

        return Values.TryGetValue(key, out var value)
            ? (T)value
            : throw new KeyNotFoundException($"no stored value for {key}");
    }
}
