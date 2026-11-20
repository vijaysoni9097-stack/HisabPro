using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace HisabPro.Sync;

public sealed class RemoteDatabaseConnection(IRemoteDatabase remote, string schemaId) : DbConnection
{
    internal readonly Guid Session = Guid.NewGuid();
    private ConnectionState state;
    [AllowNull] public override string ConnectionString { get; set; } = "Data Source=HisabPro-shared";
    public override string Database => "HisabPro";
    public override string DataSource => "Paired device";
    public override string ServerVersion => "3.0";
    public override ConnectionState State => state;
    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
    internal Task<DatabaseResult> SendAsync(string action, string? sql = null, SqlParameter[]? parameters = null, CancellationToken token = default) =>
        remote.ExecuteAsync(new(Session, action, sql, parameters), token);
    public override void Open() => OpenAsync().GetAwaiter().GetResult();
    public override async Task OpenAsync(CancellationToken token)
    {
        if (state == ConnectionState.Open) return;
        await SendAsync("open", schemaId, token: token).ConfigureAwait(false);
        state = ConnectionState.Open;
    }
    public override void Close()
    {
        if (state != ConnectionState.Open) return;
        state = ConnectionState.Closed;
        // Closing a context must not mask the original save/disconnection error.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { SendAsync("close", token: timeout.Token).GetAwaiter().GetResult(); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException) { }
    }
    protected override void Dispose(bool disposing) { if (disposing) Close(); base.Dispose(disposing); }
    protected override DbCommand CreateDbCommand() => new RemoteCommand(this);
    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        SendAsync("begin").GetAwaiter().GetResult();
        return new RemoteTransaction(this);
    }
    protected override async ValueTask<DbTransaction> BeginDbTransactionAsync(IsolationLevel isolationLevel, CancellationToken token)
    {
        await SendAsync("begin", token: token).ConfigureAwait(false);
        return new RemoteTransaction(this);
    }
    private sealed class RemoteTransaction(RemoteDatabaseConnection connection) : DbTransaction
    {
        private bool finished;
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;
        protected override DbConnection DbConnection => connection;
        public override void Commit() => CommitAsync().GetAwaiter().GetResult();
        public override void Rollback() => RollbackAsync().GetAwaiter().GetResult();
        public override async Task CommitAsync(CancellationToken token = default) { await connection.SendAsync("commit", token: token).ConfigureAwait(false); finished = true; }
        public override async Task RollbackAsync(CancellationToken token = default) { await connection.SendAsync("rollback", token: token).ConfigureAwait(false); finished = true; }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !finished) { try { Rollback(); } catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException) { } }
            base.Dispose(disposing);
        }
    }
    private sealed class RemoteCommand(RemoteDatabaseConnection connection) : DbCommand
    {
        private readonly RemoteParameters parameters = new();
        [AllowNull] public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; } = 30;
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; } = connection;
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => parameters;
        protected override DbParameter CreateDbParameter() => new RemoteParameter();
        public override void Cancel() { }
        public override void Prepare() { }
        private Task<DatabaseResult> Run(CancellationToken token) => connection.SendAsync("sql", CommandText,
            parameters.Cast<DbParameter>().Select(p => new SqlParameter(p.ParameterName, p.DbType, DbValue.From(p.Value))).ToArray(), token);
        public override int ExecuteNonQuery() => ExecuteNonQueryAsync().GetAwaiter().GetResult();
        public override async Task<int> ExecuteNonQueryAsync(CancellationToken token) => (await Run(token).ConfigureAwait(false)).Affected;
        public override object? ExecuteScalar() => ExecuteScalarAsync().GetAwaiter().GetResult();
        public override async Task<object?> ExecuteScalarAsync(CancellationToken token)
        {
            var result = await Run(token).ConfigureAwait(false);
            return result.Sets.FirstOrDefault()?.Rows.FirstOrDefault()?.FirstOrDefault()?.ToObject();
        }
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => ExecuteDbDataReaderAsync(behavior, default).GetAwaiter().GetResult();
        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken token) => new RemoteReader(await Run(token).ConfigureAwait(false));
    }
    private sealed class RemoteParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;
        public override bool IsNullable { get; set; }
        [AllowNull] public override string ParameterName { get; set; } = "";
        [AllowNull] public override string SourceColumn { get; set; } = "";
        public override object? Value { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override int Size { get; set; }
        public override void ResetDbType() => DbType = DbType.String;
    }
    private sealed class RemoteParameters : DbParameterCollection
    {
        private readonly List<DbParameter> values = [];
        public override int Count => values.Count;
        public override object SyncRoot => ((ICollection)values).SyncRoot;
        public override int Add(object value) { values.Add((DbParameter)value); return values.Count - 1; }
        public override void AddRange(Array array) { foreach (var value in array) Add(value!); }
        public override void Clear() => values.Clear();
        public override bool Contains(object value) => values.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((ICollection)values).CopyTo(array, index);
        public override IEnumerator GetEnumerator() => values.GetEnumerator();
        public override int IndexOf(object value) => values.IndexOf((DbParameter)value);
        public override int IndexOf(string name) => values.FindIndex(p => p.ParameterName == name);
        public override void Insert(int index, object value) => values.Insert(index, (DbParameter)value);
        public override void Remove(object value) => values.Remove((DbParameter)value);
        public override void RemoveAt(int index) => values.RemoveAt(index);
        public override void RemoveAt(string name) => RemoveAt(IndexOf(name));
        protected override DbParameter GetParameter(int index) => values[index];
        protected override DbParameter GetParameter(string name) => GetParameter(IndexOf(name));
        protected override void SetParameter(int index, DbParameter value) => values[index] = value;
        protected override void SetParameter(string name, DbParameter value) { var index = IndexOf(name); if (index < 0) Add(value); else SetParameter(index, value); }
    }
    private sealed class RemoteReader(DatabaseResult result) : DbDataReader
    {
        private int set, row = -1;
        private bool closed;
        private RowSet Current => result.Sets[set];
        public override int FieldCount => result.Sets.Length == 0 ? 0 : Current.Names.Length;
        public override bool HasRows => result.Sets.Length != 0 && Current.Rows.Length != 0;
        public override bool IsClosed => closed;
        public override int RecordsAffected => result.Affected;
        public override int Depth => 0;
        public override object this[int ordinal] => GetValue(ordinal);
        public override object this[string name] => GetValue(GetOrdinal(name));
        public override bool Read() => result.Sets.Length != 0 && ++row < Current.Rows.Length;
        public override bool NextResult() { row = -1; return ++set < result.Sets.Length; }
        public override string GetName(int ordinal) => Current.Names[ordinal];
        public override string GetDataTypeName(int ordinal) => Current.Types[ordinal];
        public override Type GetFieldType(int ordinal) => Current.Types[ordinal] switch { "INTEGER" => typeof(long), "REAL" => typeof(double), "BLOB" => typeof(byte[]), _ => typeof(string) };
        public override int GetOrdinal(string name) { var i = Array.FindIndex(Current.Names, n => n.Equals(name, StringComparison.OrdinalIgnoreCase)); return i >= 0 ? i : throw new IndexOutOfRangeException(name); }
        public override object GetValue(int ordinal) => Current.Rows[row][ordinal].ToObject();
        public override int GetValues(object[] values) { var count = Math.Min(values.Length, FieldCount); for (var i=0;i<count;i++) values[i]=GetValue(i); return count; }
        public override bool IsDBNull(int ordinal) => GetValue(ordinal) is DBNull;
        private T ConvertValue<T>(int ordinal) => (T)Convert.ChangeType(GetValue(ordinal), typeof(T), CultureInfo.InvariantCulture);
        public override bool GetBoolean(int ordinal) => ConvertValue<bool>(ordinal);
        public override byte GetByte(int ordinal) => ConvertValue<byte>(ordinal);
        public override char GetChar(int ordinal) => ConvertValue<char>(ordinal);
        public override short GetInt16(int ordinal) => ConvertValue<short>(ordinal);
        public override int GetInt32(int ordinal) => ConvertValue<int>(ordinal);
        public override long GetInt64(int ordinal) => ConvertValue<long>(ordinal);
        public override float GetFloat(int ordinal) => ConvertValue<float>(ordinal);
        public override double GetDouble(int ordinal) => ConvertValue<double>(ordinal);
        public override decimal GetDecimal(int ordinal) => ConvertValue<decimal>(ordinal);
        public override string GetString(int ordinal) => ConvertValue<string>(ordinal);
        public override DateTime GetDateTime(int ordinal) => DateTime.Parse(GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        public override Guid GetGuid(int ordinal) => Guid.Parse(GetString(ordinal));
        public override long GetBytes(int ordinal,long offset,byte[]? buffer,int bufferOffset,int length)
        { var bytes=(byte[])GetValue(ordinal); if(buffer is null)return bytes.Length; var n=(int)Math.Min(length,bytes.Length-offset); Array.Copy(bytes,offset,buffer,bufferOffset,n);return n; }
        public override long GetChars(int ordinal,long offset,char[]? buffer,int bufferOffset,int length)
        { var chars=GetString(ordinal).ToCharArray(); if(buffer is null)return chars.Length;var n=(int)Math.Min(length,chars.Length-offset);Array.Copy(chars,offset,buffer,bufferOffset,n);return n; }
        public override IEnumerator GetEnumerator() => new DbEnumerator(this, false);
        public override void Close() => closed = true;
    }
}
