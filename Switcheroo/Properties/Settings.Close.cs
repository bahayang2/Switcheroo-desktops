using System.Configuration;

namespace Switcheroo.Properties
{
    internal sealed partial class Settings
    {
        [UserScopedSetting, DefaultSettingValue("2")]
        public int CloseConfirmationThreshold
        {
            get => (int)this[nameof(CloseConfirmationThreshold)];
            set => this[nameof(CloseConfirmationThreshold)] = value;
        }
    }
}
