namespace MainCore.Errors
{
    // 2026-12-07: "no adventure to start" is the normal answer of Start adventure (11 of 11 skips in the 2026-12-05 log), not a
    // problem. A type of its own lets ErrorLoggingBehavior stay quiet; the text is what StartAdventureTask matches.
    public sealed class NoAdventureError : Error
    {
        public const string Text = "No adventure available";

        public NoAdventureError() : base(Text)
        {
        }
    }
}
