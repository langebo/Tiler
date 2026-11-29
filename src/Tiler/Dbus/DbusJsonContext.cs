using System.Text.Json.Serialization;

namespace Tiler.DBus;

[JsonSerializable(typeof(WindowInfo))]
[JsonSerializable(typeof(IEnumerable<WindowInfo>))]
[JsonSerializable(typeof(List<HelperWindow>))]
[JsonSerializable(typeof(List<HelperMonitor>))]
internal partial class DbusJsonContext : JsonSerializerContext
{
}