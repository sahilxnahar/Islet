// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Controls;

namespace Islet.Languages.Tests;

public partial class TestPage : UserControl
{
    public TestPage()
    {
        InitializeComponent();
        PageText.Translate(this);
    }
}
