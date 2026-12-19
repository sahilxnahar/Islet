// Islet.App references both WPF and WinForms — WPF for everything the user sees,
// WinForms purely for NotifyIcon, which WPF still does not provide. The two share a
// dozen type names, so the ambiguous ones are pinned here, once, instead of being
// fully qualified at every use. An alias beats a namespace import, so files that say
// `using System.Windows.Forms;` still get the WPF type for these names.

global using Button = System.Windows.Controls.Button;
global using CheckBox = System.Windows.Controls.CheckBox;
global using ComboBox = System.Windows.Controls.ComboBox;
global using MessageBox = System.Windows.MessageBox;
global using TextBlock = System.Windows.Controls.TextBlock;
