using MainCore.Entities;
using MainCore.Services;

namespace MainCore.Test.Services
{
    public class ManualPauseMemoryTest
    {
        private static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0);

        [Fact]
        public void NotArmed_IsNeverDue()
        {
            var account = new AccountId(930001);
            ManualPauseMemory.IsArmed(account).ShouldBeFalse();
            ManualPauseMemory.IsDue(account, Now.AddDays(1)).ShouldBeFalse();
        }

        [Fact]
        public void Set_IsDueAfterThirtyMinutes()
        {
            var account = new AccountId(930002);
            ManualPauseMemory.Set(account, Now);
            ManualPauseMemory.IsDue(account, Now.AddMinutes(29)).ShouldBeFalse();
            ManualPauseMemory.IsDue(account, Now.AddMinutes(30)).ShouldBeTrue();
            ManualPauseMemory.Clear(account);
        }

        [Fact]
        public void Announcement_IsGivenOnce()
        {
            var account = new AccountId(930003);
            ManualPauseMemory.Set(account, Now);
            ManualPauseMemory.TryTakeAnnouncement(account, out var resumeAt).ShouldBeTrue();
            resumeAt.ShouldBe(Now.AddMinutes(30));
            ManualPauseMemory.TryTakeAnnouncement(account, out _).ShouldBeFalse();
            ManualPauseMemory.Clear(account);
        }

        [Fact]
        public void Clear_DisarmsAndIsPerAccount()
        {
            var a = new AccountId(930004);
            var b = new AccountId(930005);
            ManualPauseMemory.Set(a, Now);
            ManualPauseMemory.IsArmed(b).ShouldBeFalse();
            ManualPauseMemory.Clear(a);
            ManualPauseMemory.IsDue(a, Now.AddHours(1)).ShouldBeFalse();
        }
    }
}
