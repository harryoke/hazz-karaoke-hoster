using System;
using System.Linq;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
internal static class ContextMenuChecks {
 internal static void Run(string path) {
 var watchdog=new System.Threading.Timer(_=>{Console.WriteLine("FAIL dispatcher timed out");Environment.Exit(2);},null,15000,System.Threading.Timeout.Infinite);
 var app=new Application();
 var doc=XDocument.Load(path); XNamespace ns="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
 var resources=doc.Root!.Element(ns+"Window.Resources")!;
 var dictionary=new XElement(ns+"ResourceDictionary",doc.Root.Attributes().Where(a=>a.IsNamespaceDeclaration).Select(a=>new XAttribute(a)),resources.Elements());
 dictionary.SetAttributeValue(XNamespace.Xmlns+"local", "clr-namespace:HazzKaraokeHoster.App;assembly=Hazz Karaoke Hoster");
 foreach(var el in dictionary.Descendants().ToArray()) if(el.Name.NamespaceName=="clr-namespace:HazzKaraokeHoster.App") el.Name=XName.Get(el.Name.LocalName,"clr-namespace:HazzKaraokeHoster.App;assembly=Hazz Karaoke Hoster");
 var styles=(ResourceDictionary)XamlReader.Parse(dictionary.ToString());
 var window=new Window { Width=800,Height=400,Resources=styles,ShowActivated=false,ShowInTaskbar=false };
 var panel=new StackPanel();window.Content=panel;
 var type=typeof(HazzKaraokeHoster.App.MainWindow);
 var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
 // No MainWindow constructor: no live databases, settings or playback are opened.
 var host=(HazzKaraokeHoster.App.MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
 var deckA=new ListBox {Height=70};var deckB=new ListBox {Height=70};var search=new DataGrid {Height=140,AutoGenerateColumns=false};search.Columns.Add(new DataGridTextColumn{Header="Song",Binding=new System.Windows.Data.Binding("Title")});
 type.GetField("DeckAPlaylist",flags)!.SetValue(host,deckA);type.GetField("DeckBPlaylist",flags)!.SetValue(host,deckB);type.GetField("SearchGrid",flags)!.SetValue(host,search);
 type.GetMethod("SetupMusicContextMenus",flags)!.Invoke(host,null);
 var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };int ticks=0;timer.Tick+=(_,_)=>ticks++;timer.Start();
 app.Startup+=async(_,_)=>{try {
 Console.WriteLine("SHOW");window.Show();
 foreach(string name in new[]{"Deck 1","Deck 2","Search"}) {
 Control list;ContextMenu menu;
 if(name=="Search") {
 list=search;search.ItemsSource=Enumerable.Range(0,20000).Select(i=>new HazzKaraokeHoster.Core.Models.SongRecord(i,"Artist","Song","","",@"Z:\unavailable\song"+i+".mp3","MP3",0,null)).ToArray();
 search.SelectedIndex=-1;
 search.PreviewMouseRightButtonDown+=(_,e)=>type.GetMethod("SearchGrid_PreviewMouseRightButtonDown",flags)!.Invoke(host,new object[]{search,e});
 menu=new ContextMenu();foreach(var tag in new[]{"Favourite","RemoveDatabase","RemoveMissing"})menu.Items.Add(new MenuItem{Header=tag,Tag=tag});
 menu.Opened+=(_,e)=>type.GetMethod("SearchContextMenu_Opened",flags)!.Invoke(host,new object[]{menu,e});search.ContextMenu=menu;
 }else {
 Console.WriteLine("SETUP "+name);var deck=name=="Deck 1"?deckA:deckB;deck.SelectionMode=SelectionMode.Extended;deck.ItemTemplate=(DataTemplate)styles["MusicPlaylistItemTemplate"];deck.ItemContainerStyle=(Style)styles["MusicPlaylistItemStyle"];list=deck;deck.Items.Add(new HazzKaraokeHoster.App.MusicQueueItem{FilePath=@"Z:\unavailable\song.mp3",Title="Song"});deck.SelectedIndex=-1;menu=deck.ContextMenu;
 }
 Console.WriteLine("LAYOUT "+name);panel.Children.Add(list);window.UpdateLayout();
 Console.WriteLine("OPENING "+name);
 if(list is ListBox lb) {var row=(ListBoxItem)lb.ItemContainerGenerator.ContainerFromIndex(0);list.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Right){RoutedEvent=UIElement.PreviewMouseRightButtonDownEvent,Source=row});}
 if(list is DataGrid dg) {var row=(DataGridRow)dg.ItemContainerGenerator.ContainerFromIndex(0);list.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Right){RoutedEvent=UIElement.PreviewMouseRightButtonDownEvent,Source=row});if(dg.SelectedItem==null)throw new Exception("Search row was not selected");}
 if(list is ListBox selectedList && selectedList.SelectedItem==null)throw new Exception("Deck row was not selected");
 var started=System.Diagnostics.Stopwatch.StartNew();int before=ticks;menu.PlacementTarget=list;menu.IsOpen=true;
 await System.Threading.Tasks.Task.Delay(150);if(!menu.IsOpen||ticks<=before||started.ElapsedMilliseconds>2000)throw new Exception("Menu/dispatcher failed");
 menu.IsOpen=false;Console.WriteLine("PASS "+name+" menu opens and dispatcher remains responsive");
 }
 window.Close();app.Shutdown(0);
 }catch(Exception ex){Console.WriteLine(ex);app.Shutdown(1);}};
 Environment.ExitCode=app.Run();
 }
}
