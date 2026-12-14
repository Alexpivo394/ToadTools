using System.ComponentModel;
using System.Windows;
using Aerodynamics.ViewModels;
using ToadTools.UI.Services;

namespace Aerodynamics.Views;

public sealed partial class StartView
{
    private readonly StartViewModel viewModel;

    public StartView(StartViewModel viewModel)
    {
        InitializeComponent();
        ThemePreference.Apply();
        this.viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Finished += (_, _) => DialogResult = true;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DialogResult != true)
            viewModel.SaveState();
        base.OnClosing(e);
    }
}
