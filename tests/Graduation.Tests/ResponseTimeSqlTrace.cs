using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlClient.Diagnostics;

// Test-process only. Never serialize diagnostic payloads, messages, parameters or connection strings.
internal sealed class ResponseTimeSqlTrace : IObserver<DiagnosticListener>,
    IObserver<KeyValuePair<string, object?>>, IDisposable
{
    readonly IDisposable listeners;
    IDisposable? events;
    readonly ConcurrentDictionary<Guid, (int Round, string Stage, int? Spid, DateTime Utc, long Start)> pending = new();
    readonly ConcurrentQueue<string> rows = new();
    readonly TextWriter output;
    public int Round { get; set; }

    public ResponseTimeSqlTrace(TextWriter output)
    {
        this.output = output;
        listeners = DiagnosticListener.AllListeners.Subscribe(this);
    }

    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name == "SqlClientDiagnosticListener")
            events = listener.Subscribe(this, name => name is SqlClientCommandBefore.Name or SqlClientCommandAfter.Name
                or SqlClientCommandError.Name or SqlClientConnectionOpenBefore.Name or SqlClientConnectionOpenAfter.Name
                or SqlClientConnectionOpenError.Name);
    }

    public void OnNext(KeyValuePair<string, object?> item)
    {
        if (Round == 0) return;
        switch (item.Value)
        {
            case SqlClientConnectionOpenBefore e:
                pending[e.OperationId] = (Round, "open", null, DateTime.UtcNow, e.Timestamp);
                break;
            case SqlClientCommandBefore e when e.Command.CommandText is "dbo.AuthReadSession" or "dbo.SubmitApplication":
                var stage = e.Command.CommandText == "dbo.AuthReadSession" ? "session" : "submit";
                pending[e.OperationId] = (Round, stage, Spid(e.Command.Connection), DateTime.UtcNow, e.Timestamp);
                break;
            case SqlClientConnectionOpenAfter e: Finish(e.OperationId, e.Timestamp, null, Spid(e.Connection)); break;
            case SqlClientConnectionOpenError e: Finish(e.OperationId, e.Timestamp, e.Exception); break;
            case SqlClientCommandAfter e: Finish(e.OperationId, e.Timestamp, null); break;
            case SqlClientCommandError e: Finish(e.OperationId, e.Timestamp, e.Exception); break;
        }
    }

    static int? Spid(SqlConnection? db) => db?.State == ConnectionState.Open ? db.ServerProcessId : null;

    void Finish(Guid id, long end, Exception? error, int? spid = null)
    {
        if (!pending.TryRemove(id, out var p)) return;
        var ms = Stopwatch.GetElapsedTime(p.Start, end).TotalMilliseconds;
        var status = error is null ? "ok" : "error";
        while (error is not null and not SqlException) error = error.InnerException;
        var number = (error as SqlException)?.Number;
        rows.Enqueue(FormattableString.Invariant($"{p.Round},{p.Stage},{spid ?? p.Spid},{p.Utc:O},{ms:F4},{status},{number}"));
    }

    public void OnCompleted() { }
    public void OnError(Exception error) { }
    public void Dispose()
    {
        listeners.Dispose();
        events?.Dispose();
        output.WriteLine("round,stage,spid,startUtc,ms,result,sqlNumber");
        foreach (var row in rows) output.WriteLine(row);
    }
}
