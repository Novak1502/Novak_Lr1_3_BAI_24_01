using System;
using System.Windows;

namespace NovakLR_4_1_BAI_24_01
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            DataContext = new MainViewModel();
        }

        protected override void OnClosed(EventArgs e)
        {
            ((MainViewModel)DataContext).StopOnClose();
            base.OnClosed(e);
        }
    }
}