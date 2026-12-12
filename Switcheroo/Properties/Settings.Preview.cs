using System.Configuration;

namespace Switcheroo.Properties
{
    internal sealed partial class Settings
    {
        [UserScopedSetting, DefaultSettingValue("True")]
        public bool WindowPreviewEnabled
        {
            get => (bool)this[nameof(WindowPreviewEnabled)];
            set => this[nameof(WindowPreviewEnabled)] = value;
        }

        [UserScopedSetting, DefaultSettingValue("250")]
        public int WindowPreviewDelay
        {
            get => (int)this[nameof(WindowPreviewDelay)];
            set => this[nameof(WindowPreviewDelay)] = value;
        }

        [UserScopedSetting, DefaultSettingValue("320")]
        public int WindowPreviewWidth
        {
            get => (int)this[nameof(WindowPreviewWidth)];
            set => this[nameof(WindowPreviewWidth)] = value;
        }
    }
}
