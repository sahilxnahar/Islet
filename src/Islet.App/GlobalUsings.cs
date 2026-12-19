// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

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
global using Border = System.Windows.Controls.Border;
global using Label = System.Windows.Controls.Label;
global using Orientation = System.Windows.Controls.Orientation;
global using ProgressBar = System.Windows.Controls.ProgressBar;
global using RadioButton = System.Windows.Controls.RadioButton;
global using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
global using UserControl = System.Windows.Controls.UserControl;
global using Application = System.Windows.Application;
global using Brush = System.Windows.Media.Brush;
global using FontStyle = System.Drawing.FontStyle;
global using HorizontalAlignment = System.Windows.HorizontalAlignment;
