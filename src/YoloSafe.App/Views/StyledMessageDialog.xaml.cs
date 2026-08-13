using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace YoloSafe.App.Views
{

    public enum StyledMessageKind
    {
        Success,
        Warning,
        Error
    }

    public partial class StyledMessageDialog : Window
    {
        private readonly bool _isConfirmation;

        private StyledMessageDialog(
            string title,
            string message,
            StyledMessageKind kind,
            bool isConfirmation = false,
            string confirmText = "确定",
            string cancelText = "取消")
        {
            InitializeComponent();
            _isConfirmation = isConfirmation;
            TitleText.Text = title;
            MessageText.Text = message;
            ConfirmButton.Content = confirmText;
            CancelButton.Content = cancelText;
            CancelButton.Visibility = isConfirmation ? Visibility.Visible : Visibility.Collapsed;
            ApplyKind(kind);
        }

        public static void Show(string title, string message, StyledMessageKind kind)
        {
            var dialog = new StyledMessageDialog(title, message, kind);
            var owner = Application.Current?.MainWindow;
            if (owner?.IsVisible == true)
            {
                dialog.Owner = owner;
            }
            dialog.ShowDialog();
        }

        public static bool Confirm(
            string title,
            string message,
            string confirmText = "退出",
            string cancelText = "取消")
        {
            var dialog = new StyledMessageDialog(
                title,
                message,
                StyledMessageKind.Warning,
                true,
                confirmText,
                cancelText);
            var owner = Application.Current?.MainWindow;
            if (owner?.IsVisible == true)
            {
                dialog.Owner = owner;
            }

            return dialog.ShowDialog() == true;
        }

        private void ApplyKind(StyledMessageKind kind)
        {
            switch (kind)
            {
                case StyledMessageKind.Success:
                    IconBackground.Background = new SolidColorBrush(Color.FromRgb(23, 59, 42));
                    IconPath.Stroke = new SolidColorBrush(Color.FromRgb(56, 217, 138));
                    IconPath.Data = Geometry.Parse("M 1,8 L 7,14 L 19,1");
                    break;
                case StyledMessageKind.Warning:
                    IconBackground.Background = new SolidColorBrush(Color.FromRgb(75, 54, 18));
                    IconPath.Stroke = new SolidColorBrush(Color.FromRgb(240, 182, 74));
                    IconPath.Data = Geometry.Parse("M 10,1 L 19,17 L 1,17 Z M 10,6 L 10,11 M 10,14 L 10,14");
                    break;
                case StyledMessageKind.Error:
                    IconBackground.Background = new SolidColorBrush(Color.FromRgb(74, 31, 40));
                    IconPath.Stroke = new SolidColorBrush(Color.FromRgb(255, 91, 108));
                    IconPath.Data = Geometry.Parse("M 2,2 L 18,18 M 18,2 L 2,18");
                    break;
            }
        }

        private void ConfirmButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_isConfirmation)
            {
                DialogResult = true;
                return;
            }

            Close();
        }

        private void CancelButton_OnClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void CloseButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_isConfirmation)
            {
                DialogResult = false;
                return;
            }

            Close();
        }

        private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }
    }
}