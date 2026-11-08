using System.Windows;
using System.Windows.Controls;
using AmbiHub.Core;

namespace AmbiHub.Views;

public partial class ColorPage : UserControl
{
    private MainViewModel Vm => (MainViewModel)DataContext;

    public ColorPage() => InitializeComponent();

    private void ResetWhite_Click(object sender, RoutedEventArgs e)
    {
        var c = Vm.Selected?.Config.Color;
        if (c == null) return;
        c.WhiteR = c.WhiteG = c.WhiteB = 100;
    }

    private void TestWhite_Click(object sender, RoutedEventArgs e)
    {
        var d = Vm.Selected?.Config;
        if (d != null) App.Engine.StartTest(d.Id, TestPattern.White, 15);
    }
}
