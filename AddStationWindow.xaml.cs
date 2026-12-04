using System.Windows;
using System.Windows.Input;
using MessageBox = System.Windows.MessageBox;
namespace RadioTray;
public partial class AddStationWindow : Window
{
    public string StationName=>NameBox.Text.Trim(); public string StationUrl=>UrlBox.Text.Trim();
    public AddStationWindow(){InitializeComponent();}
    private void HeaderDrag(object sender, MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed){try{DragMove();}catch(InvalidOperationException){}}}
    private void WindowCloseClick(object sender,RoutedEventArgs e)=>DialogResult=false;
    private void AddClick(object sender,RoutedEventArgs e){if(StationName.Length==0){MessageBox.Show("Введите название станции.");return;}if(!Uri.TryCreate(StationUrl,UriKind.Absolute,out var uri)||!(uri.Scheme=="http"||uri.Scheme=="https")){MessageBox.Show("Введите полный адрес потока, начинающийся с http:// или https://.");return;}DialogResult=true;}
    private void CancelClick(object sender,RoutedEventArgs e)=>DialogResult=false;
}
