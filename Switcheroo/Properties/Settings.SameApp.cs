using System.Configuration;
using System.Windows.Forms;

namespace Switcheroo.Properties
{
    internal sealed partial class Settings
    {
        [UserScopedSetting, DefaultSettingValue("True")]
        public bool EnableSameAppHotKey
        {
            get => (bool)this[nameof(EnableSameAppHotKey)];
            set => this[nameof(EnableSameAppHotKey)] = value;
        }

        [UserScopedSetting, DefaultSettingValue("192")] // VK_OEM_3
        public int SameAppHotKey
        {
            get => (int)this[nameof(SameAppHotKey)];
            set => this[nameof(SameAppHotKey)] = value;
        }

        // Alt is the commit modifier and Shift reverses the direction. Never take
        // over Alt+Tab, Alt+F4, Alt+Space or modifier keys, even after an import.
        internal static bool IsSameAppKey(Keys key) => key is
            >= Keys.D0 and <= Keys.D9 or >= Keys.A and <= Keys.Z or
            >= Keys.F1 and <= Keys.F3 or >= Keys.F5 and <= Keys.F11 or
            >= Keys.OemSemicolon and <= Keys.Oemtilde or
            >= Keys.OemOpenBrackets and <= Keys.OemQuotes or Keys.OemBackslash;
    }
}
