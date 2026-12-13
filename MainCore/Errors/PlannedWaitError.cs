namespace MainCore.Errors
{
    // 2026-12-12 (live log 2026-12-12): Raid list answers "another row has the next send slot", "held for Park troops" and "not
    // enough troops, this row waits" with Skip + a new ExecuteAt (88 sends, 45 "Task Raid list failed" + 43 "Bot skip this task"
    // warnings in 10 h). The message is the explanation; TimerManager logs it as Information "Task X waits: ...".
    public sealed class PlannedWaitError : Error
    {
        public PlannedWaitError(string message) : base(message)
        {
        }
    }
}
