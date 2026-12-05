using System.Windows;
using My_clinic.Localization;
using WpfMessageBox = System.Windows.MessageBox;

namespace My_clinic
{
    /// <summary>
    /// يحل محل System.Windows.MessageBox لكل الكود داخل My_clinic (قواعد البحث عن الأسماء في C#
    /// تفضّل هذا النوع على using System.Windows)، فيترجم نص الرسالة وعنوانها في الوضع الإنجليزي.
    /// </summary>
    public static class MessageBox
    {
        private static MessageBoxOptions Opt(MessageBoxOptions o) =>
            Loc.IsEnglish ? o & ~(MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) : o;

        public static MessageBoxResult Show(string messageBoxText) =>
            WpfMessageBox.Show(Loc.T(messageBoxText));
        public static MessageBoxResult Show(string messageBoxText, string caption) =>
            WpfMessageBox.Show(Loc.T(messageBoxText), Loc.T(caption));
        public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button) =>
            WpfMessageBox.Show(Loc.T(messageBoxText), Loc.T(caption), button);
        public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon) =>
            WpfMessageBox.Show(Loc.T(messageBoxText), Loc.T(caption), button, icon);
        public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult) =>
            WpfMessageBox.Show(Loc.T(messageBoxText), Loc.T(caption), button, icon, defaultResult);
        public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options) =>
            WpfMessageBox.Show(Loc.T(messageBoxText), Loc.T(caption), button, icon, defaultResult, Opt(options));

        public static MessageBoxResult Show(Window owner, string messageBoxText) =>
            WpfMessageBox.Show(owner, Loc.T(messageBoxText));
        public static MessageBoxResult Show(Window owner, string messageBoxText, string caption) =>
            WpfMessageBox.Show(owner, Loc.T(messageBoxText), Loc.T(caption));
        public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button) =>
            WpfMessageBox.Show(owner, Loc.T(messageBoxText), Loc.T(caption), button);
        public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon) =>
            WpfMessageBox.Show(owner, Loc.T(messageBoxText), Loc.T(caption), button, icon);
        public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult) =>
            WpfMessageBox.Show(owner, Loc.T(messageBoxText), Loc.T(caption), button, icon, defaultResult);
        public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options) =>
            WpfMessageBox.Show(owner, Loc.T(messageBoxText), Loc.T(caption), button, icon, defaultResult, Opt(options));
    }
}
