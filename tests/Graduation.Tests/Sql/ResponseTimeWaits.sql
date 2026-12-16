-- Optional observer run by the coordinator on a separate existing privileged connection.
-- No grants or persistent objects. Start just before --diagnose. Set command timeout > 240s.
SET NOCOUNT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'Graduation_Test'
    THROW 52510, 'Graduation_Test only.', 1;
IF @FirstYear IS NULL OR @FirstYear NOT BETWEEN 2500 AND 9980 OR @FirstYear % 10 <> 0
    THROW 52511, 'Invalid cohort.', 1;
IF HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW SERVER PERFORMANCE STATE') <> 1
    THROW 52512, 'Observer permission unavailable. Do not grant it to the app.', 1;

DECLARE @Program nvarchar(128) = CONCAT(N'Graduation.N01.', @FirstYear),
        @Deadline datetime2(7) = DATEADD(second, 240, SYSUTCDATETIME()),
        @LastSeen datetime2(7), @Now datetime2(7);
DECLARE @Samples TABLE (
    Utc datetime2(7), Spid smallint, Blocker smallint, RequestState nvarchar(30),
    WaitType nvarchar(60), WaitMs int, AppLock bit, ElapsedMs int, CpuMs int,
    LogicalReads bigint, Writes bigint
);

WHILE SYSUTCDATETIME() < @Deadline
BEGIN
    SET @Now = SYSUTCDATETIME();
    IF EXISTS (SELECT 1 FROM sys.dm_exec_sessions
               WHERE database_id = DB_ID() AND program_name = @Program AND is_user_process = 1)
        SET @LastSeen = @Now;
    ELSE IF @LastSeen IS NOT NULL AND @Now >= DATEADD(second, 5, @LastSeen)
        BREAK;

    IF @LastSeen = @Now
        INSERT @Samples
        SELECT @Now, r.session_id, b.session_id, r.status, r.wait_type, r.wait_time,
               IIF(r.wait_resource LIKE N'APPLICATION:%', 1, 0), r.total_elapsed_time,
               r.cpu_time, r.logical_reads, r.writes
        FROM sys.dm_exec_requests r
        JOIN sys.dm_exec_sessions s ON s.session_id = r.session_id
        LEFT JOIN sys.dm_exec_sessions b ON b.session_id = r.blocking_session_id
            AND b.database_id = DB_ID() AND b.program_name = @Program
        WHERE r.database_id = DB_ID() AND s.database_id = DB_ID()
          AND s.program_name = @Program AND s.is_user_process = 1 AND r.session_id <> @@SPID;
    WAITFOR DELAY '00:00:00.100';
END;
SELECT * FROM @Samples ORDER BY Utc, Spid;
