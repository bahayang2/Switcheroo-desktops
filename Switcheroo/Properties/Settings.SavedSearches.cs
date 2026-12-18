using System.Configuration;

namespace Switcheroo.Properties
{
    internal sealed partial class Settings
    {
        [UserScopedSetting, DefaultSettingValue("[]")]
        public string SavedSearches
        {
            get => (string)this[nameof(SavedSearches)];
            set => this[nameof(SavedSearches)] = value;
        }
    }
}
