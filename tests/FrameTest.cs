using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection; using System.Text; using System.Windows; using System.Windows.Automation; using System.Windows.Controls; using System.Windows.Controls.Primitives; using System.Windows.Media; using System.Windows.Media.Imaging; using System.Windows.Threading;

/// <summary>Measures how evenly the panels move: the time between pictures, and how far the slide has come at the first of them. Run it with "frames [name]"; the result is also written to frames-name.txt.</summary>
static class FrameTest {
 sealed class Run { public List<double> Times=new List<double>(), Places=new List<double>(); }
 static void Pump(int ms){ var f=new DispatcherFrame(); var t=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(ms)}; t.Tick+=(s,e)=>{t.Stop();f.Continue=false;}; t.Start(); Dispatcher.PushFrame(f); }
 static IEnumerable<T> All<T>(DependencyObject o) where T:DependencyObject { for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++){ var c=VisualTreeHelper.GetChild(o,i); if(c is T t) yield return t; foreach(var x in All<T>(c)) yield return x; } }
 static void Press(Window w,string name){ All<Button>(w).First(b=>AutomationProperties.GetName(b).StartsWith(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

 /// <summary>Notes the pictures for a while after something was done.</summary>
 static Run Watch(Action act,Func<double> place,int ms){ var r=new Run(); var clock=System.Diagnostics.Stopwatch.StartNew(); TimeSpan? last=null; EventHandler beat=(s,e)=>{ var now=((RenderingEventArgs)e).RenderingTime; if(now==last) return; last=now; r.Times.Add(clock.Elapsed.TotalMilliseconds); r.Places.Add(place()); };
  CompositionTarget.Rendering+=beat; act(); Pump(ms); CompositionTarget.Rendering-=beat; return r; }

 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr window,out Box box); struct Box { public int Left,Top,Right,Bottom; }
 /// <summary>The window ends just above the panel once that holds still, and is whole while it moves.</summary>
 public static int Cut(){ int bad=0; void Is(bool ok,string what){ Console.WriteLine((ok?"PASS ":"FAIL ")+what); if(!ok) bad++; }
  var set=new Settings(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"settings.txt")); var w=new QuickWindow(new FakeQuick(),set,new FakeNotices()); w.WarmUp(); var handle=new System.Windows.Interop.WindowInteropHelper(w).Handle; var frame=(FrameworkElement)VisualTreeHelper.GetChild((Grid)((Grid)w.Content).Children[0],1);
  double? Top(){ return GetWindowRgnBox(handle,out var box)==0?(double?)null:box.Top; } double Wanted(double above)=>w.ActualHeight-12-frame.ActualHeight-above-32; double Above()=>(double)typeof(QuickWindow).GetProperty("Above",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);
  void Fits(string what){ var top=Top(); double wanted=Wanted(Above())*VisualTreeHelper.GetDpi(w).PixelsPerDip; /* a region is in the screen's pixels */ Is(top!=null&&Math.Abs(top.Value-wanted)<=1.01,what+": "+top+", wanted "+wanted); }
  w.ShowPanel(); Pump(250); Is(Top()==null,"whole while it opens"); Pump(1000); Is(Above()==0,"no calendar"); Fits("cut without the calendar"); Press(w,"日历通知"); Pump(1000); Is(Above()>0,"calendar there"); Fits("cut with the calendar"); Press(w,"WLAN"); Pump(200); Is(Top()==null,"whole while a list opens"); Pump(900); Fits("cut with a list"); Press(w,"WLAN"); Pump(1000); Fits("cut after the list"); Press(w,"日历通知"); Pump(100); Is(Top()==null,"whole while the calendar goes"); Pump(1000); Fits("cut without it again");
  w.HidePanel(); w.ShowPanel(); Is(w.IsVisible,"opened again while it closes"); Pump(700); w.HideAtOnce(); w.ShowPanel(); w.HidePanel(); Is(!w.IsVisible,"closed before anything was to be seen"); w.ShowPanel(); w.ShowPanel(); Pump(1000); var slide=(TranslateTransform)((UIElement)((Grid)w.Content).Children[0]).RenderTransform; Is(w.IsVisible&&slide.Y==0&&((UIElement)((Grid)w.Content).Children[0]).Opacity==1&&((UIElement)((Grid)w.Content).Children[0]).CacheMode==null,"asked for twice: there, and in its place"); Fits("cut at last"); w.HideAtOnce(); return bad; }

 /// <summary>The panels stand in the corner with the clock and come from the side of the taskbar. Run it with room for a taskbar at each side: on Wine's root window, _NET_WORKAREA.</summary>
 public static int Edges(){ int bad=0; void Is(bool ok,string what){ Console.WriteLine((ok?"PASS ":"FAIL ")+what); if(!ok) bad++; }
  var screen=System.Windows.Forms.Screen.PrimaryScreen; var all=screen.Bounds; var free=screen.WorkingArea; var wanted=free.Left>all.Left?Edge.Left:free.Right<all.Right?Edge.Right:free.Top>all.Top?Edge.Top:Edge.Bottom; Console.WriteLine("free of the taskbar: "+free+", taskbar at "+wanted); Is(TaskbarEdge.Find()==wanted,"found at the "+TaskbarEdge.Find());
  string Temp()=>Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"settings.txt"); var media=new FakeMedia(); media.L.Add(new Playing{Id="b",App="App",Title="Title",IsPlaying=true,IsCurrent=true,CanToggle=true});
  var sound=new PopupWindow(new Fake(),new FakeBrightness(),new Settings(Temp()),media); var quick=new QuickWindow(new FakeQuick(),new Settings(Temp()),new FakeNotices());
  foreach(var (what,w) in new (string,SlidingPanel)[]{("sound panel",sound),("quick settings",quick)}){ w.WarmUp(); var holder=(FrameworkElement)((Grid)w.Content).Children[0]; var slide=(TranslateTransform)holder.RenderTransform; double k=VisualTreeHelper.GetDpi(w).DpiScaleX; bool side=wanted==Edge.Left||wanted==Edge.Right; int sign=wanted==Edge.Left?-1:1;
   void InPlace(string when){ var a=holder.PointToScreen(new Point()); var b=holder.PointToScreen(new Point(holder.ActualWidth,holder.ActualHeight)); Console.WriteLine("  "+a+" to "+b); Is(Math.Abs(b.Y-free.Bottom+12*k)<2&&(wanted==Edge.Left?Math.Abs(a.X-free.Left-12*k)<2:Math.Abs(b.X-free.Right+12*k)<2),what+" in its corner "+when); }
   var xs=new List<double>(); var ys=new List<double>(); EventHandler look=(s,e)=>{ xs.Add(slide.X); ys.Add(slide.Y); }; CompositionTarget.Rendering+=look;
   bool Moved(){ var along=side?xs:ys; var across=side?ys:xs; Console.WriteLine("  "+string.Join(" ",along.Select(v=>v.ToString("0")).Distinct())); return across.All(v=>v==0)&&along.Any(v=>v*sign>20)&&along.All(v=>v*sign>=0); }
   w.ShowPanel(); Pump(900); Is(Moved(),what+" slides in from the taskbar"); InPlace("once open"); if(w==sound) Is(All<MediaCard>(w).Single().IsVisible,"with the media card");
   Press(w,w==sound?"合成":"WLAN"); Pump(700); InPlace("after growing"); if(w==quick){ Press(w,"日历通知"); Pump(700); InPlace("with the calendar"); }
   xs.Clear(); ys.Clear(); w.HidePanel(); Pump(60); w.ShowPanel(); Pump(700); InPlace("opened again while it closes"); xs.Clear(); ys.Clear(); w.Activate(); w.HidePanel(); Pump(500); Is(Moved()&&!w.IsVisible,what+" slides out to the taskbar"); CompositionTarget.Rendering-=look; }
  return bad; }

 /// <summary>The kept shadow looks as the effect did, at any scale and size.</summary>
 public static int Shadows(){ int bad=0; var white=new SolidColorBrush(Color.FromRgb(0xF3,0xF3,0xF3));
  foreach(double scale in new[]{1,1.25,1.5,1.75,2}) foreach(var size in new[]{new Size(360,200),new Size(360,44),new Size(360,84),new Size(360,640)}){
   byte[] Draw(FrameworkElement e){ var g=new Grid{UseLayoutRounding=true}; e.Width=size.Width; e.Height=size.Height; e.Margin=new Thickness(40); g.Children.Add(e); VisualTreeHelper.SetRootDpi(g,new DpiScale(scale,scale)); g.Measure(new Size(1000,1000)); g.Arrange(new Rect(g.DesiredSize)); g.UpdateLayout(); int wide=(int)Math.Ceiling(g.ActualWidth*scale),high=(int)Math.Ceiling(g.ActualHeight*scale); var b=new RenderTargetBitmap(wide,high,96*scale,96*scale,PixelFormats.Pbgra32); b.Render(g); var px=new byte[wide*high*4]; b.CopyPixels(px,wide*4,0); return px; }
   var a=Draw(new Border{CornerRadius=new CornerRadius(8),Background=white,Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=24,ShadowDepth=8,Direction=270,Opacity=.28}}); var c=Draw(new PanelShadow(white));
   int most=a.Length!=c.Length?999:a.Select((x,i)=>Math.Abs(x-c[i])).Max(), many=a.Length!=c.Length?0:a.Where((x,i)=>Math.Abs(x-c[i])>6).Count(); int under=((int)((40+size.Height+12)*scale)*(int)Math.Ceiling((size.Width+80)*scale)+(int)(200*scale))*4+3; bool ok=many<200&&a[under]>10&&a[under]<200; if(!ok) bad++; Console.WriteLine((ok?"PASS ":"FAIL ")+size+" at "+scale+": shadow "+a[under]+", greatest difference "+most+" of 255, over 6 at "+many+" of "+a.Length); }
  return bad; }

 public static int Do(string name){
  var text=new StringBuilder(); void Say(string s){ Console.WriteLine(s); text.AppendLine(s); }
  Say(name+", "+DateTime.Now.ToString("yyyy-MM-dd HH:mm")+", render tier "+(RenderCapability.Tier>>16)+", screen "+SystemParameters.PrimaryScreenWidth+"x"+SystemParameters.PrimaryScreenHeight+", animations "+SystemParameters.ClientAreaAnimation);
  string Temp()=>Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"settings.txt");
  var media=new FakeMedia(); media.L.Add(new Playing{Id="b",App="App",Title="Title",Artist="Artist",IsPlaying=true,IsCurrent=true,CanToggle=true,CanGoOn=true});
  var sound=new PopupWindow(new Fake(),new FakeBrightness(),new Settings(Temp()),media); sound.WarmUp();
  var notices=new FakeNotices(); for(int i=0;i<4;i++) notices.L.Add(new Notice{Id=(uint)i+1,App="App "+i%2,AppId="a"+i%2,Title="Title "+i,Text="Some text of a notification",Time=DateTime.Now});
  var quick=new QuickWindow(new FakeQuick(),new Settings(Temp()),notices); quick.WarmUp();
  foreach(var (what,w) in new (string,SlidingPanel)[]{("sound panel",sound),("quick settings with calendar",quick)}){
   var holder=(FrameworkElement)((Grid)w.Content).Children[0]; var slide=(TranslateTransform)holder.RenderTransform; Func<double> place=()=>slide.Y;
   void Report(string act,List<Run> runs,double length){
    // Only the pictures in which the panel moves count.
    var gaps=new List<double>(); var steps=new List<double>(); var counts=new List<int>();
    foreach(var r in runs){ int n=0; for(int i=1;i<r.Times.Count;i++){ double step=Math.Abs(r.Places[i]-r.Places[i-1]); if(step<.01) continue; if(act=="closing"&&r.Places[i]<r.Places[i-1]) break; /* hidden, and back in its place for the next time */ n++; if(act=="opening"&&n==1) step=length-r.Places[i]; // it starts out of sight
 steps.Add(step/length*100); if(n>1) gaps.Add(r.Times[i]-r.Times[i-1]); } counts.Add(n); }
    if(gaps.Count==0){ Say("  "+act+": nothing moved"); return; } gaps.Sort();
    Say("  "+act+": pictures "+counts.Average().ToString("0.0")+", between them "+gaps.Average().ToString("0.0")+" ms, 95% below "+gaps[(int)(gaps.Count*.95)].ToString("0.0")+", longest "+gaps.Last().ToString("0.0")+", largest step "+steps.Max().ToString("0")+"%"); }
   var process=System.Diagnostics.Process.GetCurrentProcess(); List<Run> open=new List<Run>(), close=new List<Run>(); double way=1; var starts=new List<double>();
   var before=process.TotalProcessorTime; var clock2=System.Diagnostics.Stopwatch.StartNew();
   for(int i=0;i<8;i++){ var r=Watch(w.ShowPanel,place,450); open.Add(r); way=(double)typeof(SlidingPanel).GetProperty("SlideDistance",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w); int m=Enumerable.Range(1,Math.Max(0,r.Places.Count-1)).FirstOrDefault(k=>Math.Abs(r.Places[k]-r.Places[k-1])>.01); if(m>0) starts.Add(r.Times[m]); w.Activate(); close.Add(Watch(w.HidePanel,place,300)); }
   process.Refresh(); Say(what+", "+holder.ActualHeight+" high, processor "+((process.TotalProcessorTime-before).TotalMilliseconds/clock2.Elapsed.TotalMilliseconds*100).ToString("0")+"% of one core");
   Report("opening",open.Skip(1).ToList(),way); if(starts.Count>0) Say("  first movement after "+starts.Average().ToString("0")+" ms"); Report("closing",close.Skip(1).ToList(),way);
   w.ShowPanel(); Pump(700); var grow=new List<Run>(); Func<double> height=()=>w==sound?holder.ActualHeight:((FrameworkElement)VisualTreeHelper.GetChild(holder,1)).ActualHeight;
   for(int i=0;i<4;i++){ grow.Add(Watch(()=>Press(w,w==sound?"合成":"WLAN"),height,400)); grow.Add(Watch(()=>Press(w,w==sound?"输出":"WLAN"),height,400)); }
   double most=grow.SelectMany(r=>r.Places).Max()-grow.SelectMany(r=>r.Places).Min(); Report("growing and shrinking",grow,Math.Max(1,most)); w.HideAtOnce(); Pump(200); }
  File.WriteAllText("frames-"+name+".txt",text.ToString()); return 0; }
}
