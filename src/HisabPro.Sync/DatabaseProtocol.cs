using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HisabPro.Sync;

public static class SyncSchema
{
    public static string Fingerprint(IEnumerable<string> migrations) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', migrations.Order(StringComparer.Ordinal)))));
}

public sealed record DbValue(string Type, string? Value)
{
    public static DbValue From(object? value) => value is null or DBNull ? new("null", null) : value switch
    {
        byte[] bytes => new("bytes", Convert.ToBase64String(bytes)),
        DateTime date => new("date", date.ToString("O", CultureInfo.InvariantCulture)),
        DateTimeOffset date => new("offset", date.ToString("O", CultureInfo.InvariantCulture)),
        Guid guid => new("guid", guid.ToString()),
        bool flag => new("bool", flag ? "1" : "0"),
        decimal number => new("decimal", number.ToString(CultureInfo.InvariantCulture)),
        double or float => new("double", Convert.ToString(value, CultureInfo.InvariantCulture)),
        sbyte or byte or short or ushort or int or uint or long => new("long", Convert.ToString(value, CultureInfo.InvariantCulture)),
        string text => new("string", text),
        _ => throw new NotSupportedException("Unsupported sync database value.")
    };
    public object ToObject() => Type switch
    {
        "null" => DBNull.Value, "bytes" => Convert.FromBase64String(Value!), "date" => DateTime.Parse(Value!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        "offset" => DateTimeOffset.Parse(Value!, CultureInfo.InvariantCulture), "guid" => Guid.Parse(Value!), "bool" => Value == "1",
        "decimal" => decimal.Parse(Value!, CultureInfo.InvariantCulture), "double" => double.Parse(Value!, CultureInfo.InvariantCulture),
        "long" => long.Parse(Value!, CultureInfo.InvariantCulture), "string" => Value!, _ => throw new FormatException("Unsupported sync value type.")
    };
}
public sealed record SqlParameter(string Name, DbType Type, DbValue Value);
public sealed record DatabaseRequest(Guid Session, string Action, string? Sql = null, SqlParameter[]? Parameters = null);
public sealed record RowSet(string[] Names, string[] Types, DbValue[][] Rows);
public sealed record DatabaseResult(RowSet[] Sets, int Affected = -1);
public interface IRemoteDatabase
{
    Task<DatabaseResult> ExecuteAsync(DatabaseRequest request, CancellationToken token = default);
}
