using Bloxstrap.UI.ViewModels.Settings;

namespace Bloxstrap.UI.Elements.Settings.Pages
{
    public partial class DiagnosticsPage
    {
        public DiagnosticsPage()
        {
            DataContext = new DiagnosticsViewModel();
            InitializeComponent();
        }
    }
}
