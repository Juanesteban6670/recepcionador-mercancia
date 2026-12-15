using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Accessibility;

partial class Recepcionador : Form {
  static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
  static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");
  static readonly Regex Sci = new Regex(@"^[+-]?\d+(?:[.,]\d+)?E[+-]?\d+$", RegexOptions.IgnoreCase);
  static readonly Regex Serial = new Regex(@"^[\p{L}\p{N}][\p{L}\p{N}_.\-/]*$");
  static readonly Regex Cell = new Regex(@"^(Lote/Serial|Pendiente|Recibido|Recibir|Sel|Código|Dependencia Destino|N. Traslado) row (\d+)$", RegexOptions.IgnoreCase);
  readonly TextBox input = new TextBox { Multiline=true, ScrollBars=ScrollBars.Vertical, Dock=DockStyle.Fill };
  readonly Button cancel = new Button {Text="Detener", AutoSize=true, Enabled=false};
  CancellationTokenSource scanCancel;
  bool allChecked;
  readonly Button search = new Button { Text="Buscar en En Tránsito", AutoSize=true };
  readonly Button demo = new Button { Text="Ver ejemplo", AutoSize=true };
  readonly Button clear = new Button { Text="Limpiar lecturas", AutoSize=true };
  readonly Label status = new Label { AutoSize=true, MaximumSize=new Size(870,0), Padding=new Padding(0,5,0,5) };
  readonly DataGridView output = new DataGridView { Dock=DockStyle.Fill, ReadOnly=true, AllowUserToAddRows=false, AllowUserToDeleteRows=false, RowHeadersVisible=false, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill };
  readonly Dictionary<string,Snapshot> history=new Dictionary<string,Snapshot>(Cmp);
  class Row { public string Code="", Pending="", Received=""; }
  class Snapshot { public string Doc,Destination; public bool Full; public SortedDictionary<int,Row> Rows=new SortedDictionary<int,Row>(); }
  class Input { public string Code, Error; }
  class Match { public Snapshot S; public Row R; }
  [STAThread] static void Main(string[] args) {
    if (args.Length==1 && args[0]=="--autoprueba"){ Environment.Exit(SelfTest()&&ReceiptSelfTest()?0:1); return; }
    previewOnly=args.Length==1&&args[0]=="--solo-validar";
    SetProcessDPIAware();
    Application.EnableVisualStyles();
    Application.SetCompatibleTextRenderingDefault(false);
    Application.Run(new Recepcionador());
  }
  Recepcionador(){
    Text=previewOnly?"Recepcionador de mercancía | V3.1 · Solo validar":"Recepcionador de mercancía | V3.1 · Piloto de recepción";
    ClientSize=new Size(920,640); MinimumSize=new Size(850,480); StartPosition=FormStartPosition.CenterScreen;
    Font=new Font("Segoe UI",10);
    var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=6, Padding=new Padding(14) };
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,110));
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    var header=new Label { Text="Pega o escanea los seriales (uno por línea).", AutoSize=true, Padding=new Padding(0,0,0,5) };
    var bar=new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, WrapContents=false, Padding=new Padding(0,7,0,0) };
    bar.Controls.Add(search); bar.Controls.Add(cancel); bar.Controls.Add(demo); bar.Controls.Add(clear); ConfigureReceipt(bar);
    foreach(var name in new[]{"Serial","Resultado","N.º traslado","Destino","Pendiente","Recibido"}) output.Columns.Add(name,name);
    output.Columns[0].FillWeight=120; output.Columns[1].FillWeight=170;
    output.Columns[4].FillWeight=60; output.Columns[5].FillWeight=60;
    layout.Controls.Add(header,0,0); layout.Controls.Add(input,0,1); layout.Controls.Add(bar,0,2);
    layout.Controls.Add(status,0,3); layout.Controls.Add(output,0,4);
    layout.Controls.Add(new Label { AutoSize=true, Text="Piloto de recepción: confirma cada traslado. Usa únicamente la sesión y los permisos activos.", Padding=new Padding(0,7,0,0) },0,5);
    Controls.Add(layout);
    status.Text="Abre En Tránsito, consulta el rango de fechas y quita los filtros de texto. No uses General Ledger mientras busca.";
    search.Click+=async (o,e)=>await Read(); demo.Click+=(o,e)=>Demo(); clear.Click+=(o,e)=>{history.Clear();allChecked=false;realScan=false;ShowResults();RefreshReceive();status.Text="Lecturas eliminadas de esta sesión.";};
    input.TextChanged+=(o,e)=>{ShowResults();RefreshReceive();}; cancel.Click+=(o,e)=>{if(scanCancel!=null)scanCancel.Cancel();};
    FormClosing+=(o,e)=>{if(receiptBusy)e.Cancel=true;else if(scanCancel!=null)scanCancel.Cancel();};
  }
  static List<Input> Parse(string text){
    var seen=new HashSet<string>(Cmp);var result=new List<Input>();
    foreach(var raw in Regex.Split(text ?? "",@"[\r\n\t|]+")){
      var s=raw.Trim(); if(s.Length>=2&&s[0]=='"'&&s[s.Length-1]=='"')s=s.Substring(1,s.Length-2).Trim();
      if(s.StartsWith("'"))s=s.Substring(1).Trim();
      if(s==""||Regex.IsMatch(s,@"^[-: ]+$")||s.Equals("Serial",StringComparison.OrdinalIgnoreCase)||s.Equals("Lote/Serial",StringComparison.OrdinalIgnoreCase)||!seen.Add(s))continue;
      result.Add(new Input{Code=s, Error=Sci.IsMatch(s)?"Pega el número completo":!Serial.IsMatch(s)?"Formato no reconocido":null});
    }
    return result;
  }
  static string Value(AutomationElement e) {
    if(e==null)return "";
    object p;
    if(e.TryGetCurrentPattern(ValuePattern.Pattern,out p))return ((ValuePattern)p).Current.Value??"";
    var legacy=LegacyPattern(); var property=AutomationProperty.LookupById(30093); if(legacy!=null&&property!=null&&e.TryGetCurrentPattern(legacy,out p)){var prop=e.GetCurrentPropertyValue(property,true);if(prop is string)return (string)prop;}
    return "";
  }
  static AutomationPattern LegacyPattern(){return AutomationPattern.LookupById(10018);}
  static string AxName(AutomationElement e){return e==null?"":e.Current.Name??"";}
  static AutomationElement Find(AutomationElement root,string id){return root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id));}
  static AutomationElement Window(){
    var windows=AutomationElement.RootElement.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,"CMI Traslados entre Dependencias"));
    var eligible=new List<AutomationElement>();
    foreach(AutomationElement e in windows){
      int pid=e.Current.ProcessId;
      using(var process=Process.GetProcessById(pid)){
        if(!Cmp.Equals(process.ProcessName,"General Ledger"))continue;
      }
      var state=Find(e,"comboEstado");
      var v=Value(state);
      if(v.Length==0)v=AxName(state);
      if(Cmp.Equals(v.Trim(),"En Transito")||Cmp.Equals(v.Trim(),"En Tránsito"))eligible.Add(e);
    }
    if(eligible.Count==0)throw new InvalidOperationException("Abre CMI Traslados entre Dependencias, elige En Tránsito y pulsa Consultar.");
    if(eligible.Count!=1)throw new InvalidOperationException("Deja abierta una sola ventana de traslados en tránsito.");
    return eligible[0];
  }

  class AccessibleCell { public string Name, Value; public bool Selected,Scroll;public IAccessible Owner;public object ChildId; }
  [DllImport("oleacc.dll")]
  static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint dwId, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IAccessible output);
  [DllImport("oleacc.dll")]
  static extern int AccessibleChildren(IAccessible container,int start,int count,[Out,MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.Struct,SizeParamIndex=2)] object[] children,out int obtained);
  static void Walk(IAccessible container,object id,bool branchSelected,int depth,List<AccessibleCell> result,ref int budget){
    if(depth>10||--budget<0)return;
    string name="",value=""; bool selected=false;
    try{name=container.get_accName(id)??"";}catch(COMException){}
    try{value=container.get_accValue(id)??"";}catch(COMException){}
    try{var x=container.get_accState(id);selected=x is int&&(((int)x)&6)!=0;}catch(COMException){}
    if(Cell.IsMatch(name))result.Add(new AccessibleCell{Name=name,Value=value,Selected=selected||branchSelected,Owner=container,ChildId=id});
    else if(name.IndexOf("desplazamiento",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("scroll",StringComparison.OrdinalIgnoreCase)>=0){
      try{
        object role=container.get_accRole(id),state=container.get_accState(id);
        int x,y,w,h;container.accLocation(out x,out y,out w,out h,id);
        if(role is int&&(int)role==3&&h>25&&h>w*2&&w>0&&state is int&&(((int)state)&0x18001)==0)result.Add(new AccessibleCell{Scroll=true,Name=name});
      }catch(COMException){}
    }
    if(!(id is int)||((int)id)!=0)return;
    int count;
    try{count=Math.Min(container.accChildCount,Math.Min(1500,budget));}catch(COMException){return;}
    if(count<=0)return;
    var children=new object[count];int actual;
    if(AccessibleChildren(container,0,count,children,out actual)<0)return;
    for(int j=0;j<actual&&budget>0;j++){
      var child=children[j] as IAccessible;
      if(child!=null)Walk(child,0,(selected&&name.StartsWith("Fila ",StringComparison.OrdinalIgnoreCase))||branchSelected,depth+1,result,ref budget);
      else if(children[j] is int)Walk(container,children[j],(selected&&name.StartsWith("Fila ",StringComparison.OrdinalIgnoreCase))||branchSelected,depth+1,result,ref budget);
    }
  }
  static List<AccessibleCell> LegacyCells(AutomationElement grid){
    var result=new List<AccessibleCell>();
    if(grid==null||grid.Current.NativeWindowHandle==0)return result;
    Guid iid=typeof(IAccessible).GUID; IAccessible acc;
    if(AccessibleObjectFromWindow(new IntPtr(grid.Current.NativeWindowHandle),unchecked((uint)-4),ref iid,out acc)>=0&&acc!=null){
      int limit=5000; Walk(acc,0,false,0,result,ref limit);
    }
    return result;
  }
  static void Set(Row row,string field,string val){
    if(Cmp.Equals(field,"Lote/Serial"))row.Code=val.Trim();
    else if(Cmp.Equals(field,"Pendiente"))row.Pending=val.Trim();
    else if(Cmp.Equals(field,"Recibido"))row.Received=val.Trim();
  }

  [StructLayout(LayoutKind.Sequential)] struct PointN { public int X,Y; public PointN(int x,int y){X=x;Y=y;} }
  [StructLayout(LayoutKind.Sequential)] struct RectN { public int L,T,R,B; }
  [DllImport("user32.dll")] static extern bool GetCursorPos(out PointN p);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PointN p);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
  [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h,ref PointN p);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out RectN r);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h,uint m,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
  static IntPtr Pack(int lo,int hi){return new IntPtr(unchecked((int)((uint)(ushort)lo|((uint)(ushort)hi<<16))));}
  static bool Send(IntPtr h,uint m,IntPtr w,IntPtr l){IntPtr v;return SendMessageTimeout(h,m,w,l,2,900,out v)!=IntPtr.Zero;}
  class DocumentRow { public string Number="",Destination=""; public AccessibleCell Cell; }
  class ScanResult { public List<Snapshot> Captures=new List<Snapshot>();public string Warning="";public bool Complete;public int Listed; }
  static IntPtr VerifiedHandle(AutomationElement window,AutomationElement grid,string id){
    if(grid==null||grid.Current.AutomationId!=id||grid.Current.ProcessId!=window.Current.ProcessId)
      throw new InvalidOperationException("La tabla esperada ya no está disponible: "+id+".");
    var h=new IntPtr(grid.Current.NativeWindowHandle);var root=new IntPtr(window.Current.NativeWindowHandle);uint pid;
    GetWindowThreadProcessId(h,out pid);
    if(h==IntPtr.Zero||root==IntPtr.Zero||!IsWindowVisible(h)||!IsChild(root,h)||pid!=window.Current.ProcessId)
      throw new InvalidOperationException("No se pudo identificar de forma segura "+id+".");
    return h;
  }
  static void RequireTransit(AutomationElement state){
    string v=Value(state);if(v.Length==0)v=AxName(state);
    if(!Cmp.Equals(v.Trim(),"En Transito")&&!Cmp.Equals(v.Trim(),"En Tránsito"))
      throw new InvalidOperationException("La vista dejó de estar en En Tránsito.");
  }
  static void RequireNoSearchFilter(AutomationElement grid){
    var find=grid.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.AutomationIdProperty,"FindControl"));
    if(find==null)return;
    var field=Find(find,"teFind");var txt=Value(field);
    if(!String.IsNullOrWhiteSpace(txt))throw new InvalidOperationException("Vacía el filtro de búsqueda interno de Documentos o Artículos antes de iniciar.");
  }
  static bool Contiguous(IEnumerable<int> data){
    var nums=data.Distinct().OrderBy(i=>i).ToArray();
    return nums.Length==0||nums.Select((n,i)=>n==i).All(x=>x);
  }
  static string DocSig(IEnumerable<DocumentRow> docs){return String.Join("|",docs.Select(x=>x.Number));}
  static List<DocumentRow> DocRows(List<AccessibleCell> c){
    var rows=new SortedDictionary<int,DocumentRow>();
    foreach(var x in c){
      var m=Cell.Match(x.Name);int n;
      if(!m.Success||!Int32.TryParse(m.Groups[2].Value,out n))continue;
      var field=m.Groups[1].Value;
      DocumentRow d;if(!rows.TryGetValue(n,out d))rows[n]=d=new DocumentRow();
      if(field.EndsWith(" Traslado",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(x.Value.Trim(),@"^\d{1,22}$")){d.Number=x.Value.Trim();d.Cell=x;}
      if(Cmp.Equals(field,"Dependencia Destino"))d.Destination=x.Value.Trim();
    }
    return rows.Values.Where(d=>d.Cell!=null).ToList();
  }
  static string ArticleSig(IEnumerable<AccessibleCell> c){
    return String.Join("|",c.Where(e=>e.Name.StartsWith("Lote/Serial row ",StringComparison.OrdinalIgnoreCase)||e.Name.StartsWith("Código row ",StringComparison.OrdinalIgnoreCase)).Select(e=>e.Name+":"+e.Value));
  }
  static bool Draft(IEnumerable<AccessibleCell> cells){
    foreach(var e in cells){
      if(e.Name.StartsWith("Sel row ",StringComparison.OrdinalIgnoreCase)&&Cmp.Equals(e.Value.Trim(),"Seleccionado"))return true;
      decimal val;
      if(e.Name.StartsWith("Recibir row ",StringComparison.OrdinalIgnoreCase)&&Decimal.TryParse(e.Value,NumberStyles.Number,Es,out val)&&val>0)return true;
    }
    return false;
  }
  static bool Vertical(List<AccessibleCell> c){return c.Any(x=>x.Scroll);}
  static bool Wheel(IntPtr h,AutomationElement grid,int delta){
    var r=grid.Current.BoundingRectangle;if(r.Width<10||r.Height<10)return false;
    return Send(h,0x020A,Pack(0,delta),Pack((int)(r.Left+r.Width/2),(int)(r.Top+r.Height*0.70)));
  }
  static void ClickDoc(AutomationElement window,AutomationElement grid,AccessibleCell c){
    if(c.Owner==null||!Regex.IsMatch(c.Name,@"^N. Traslado row \d+$",RegexOptions.IgnoreCase))throw new InvalidOperationException("No se pudo validar la celda del número de traslado.");
    var h=VerifiedHandle(window,grid,"CGridDocumentos");
    int x,y,w,hh;c.Owner.accLocation(out x,out y,out w,out hh,c.ChildId);
    if(w<6||hh<5||!Cmp.Equals(c.Owner.get_accName(c.ChildId),c.Name)||!Cmp.Equals(c.Owner.get_accValue(c.ChildId),c.Value))
      throw new InvalidOperationException("La fila del traslado cambió durante la consulta.");
    var screen=new PointN(x+w/2,y+hh/2);var pt=screen;var bound=grid.Current.BoundingRectangle;
    RectN rr;
    if(!bound.Contains(pt.X,pt.Y)||!ScreenToClient(h,ref pt)||!GetClientRect(h,out rr)||pt.X<rr.L+4||pt.X>=rr.R-18||pt.Y<rr.T+10||pt.Y>=rr.B-5)
      throw new InvalidOperationException("La fila del traslado no está completamente visible.");

    var root=new IntPtr(window.Current.NativeWindowHandle);
    if(GetForegroundWindow()!=root){
      SetForegroundWindow(root);
      for(int j=0;j<12&&GetForegroundWindow()!=root;j++)Thread.Sleep(50);
    }
    var at=WindowFromPoint(screen);
    if(GetForegroundWindow()!=root||(at!=h&&!IsChild(h,at)))
      throw new InvalidOperationException("Deja visible la ventana de General Ledger, sin cubrir la tabla Documentos.");
    PointN old;
    if(!GetCursorPos(out old)||!SetCursorPos(screen.X,screen.Y))throw new InvalidOperationException("No pude mover el puntero a la fila.");
    try{
      PointN actual;at=WindowFromPoint(screen);
      if(GetForegroundWindow()!=root||(at!=h&&!IsChild(h,at))||!GetCursorPos(out actual)||actual.X!=screen.X||actual.Y!=screen.Y)
        throw new InvalidOperationException("Cambió la ventana activa. No hice clic.");
      mouse_event(2,0,0,0,UIntPtr.Zero);mouse_event(4,0,0,0,UIntPtr.Zero);
    }finally{SetCursorPos(old.X,old.Y);}
  }
  // A unique accessibility selection can disqualify a mismatched result. Content must also change and stabilize.
  static bool ConfirmDoc(AutomationElement grid,string id){
    var d=DocRows(LegacyCells(grid));
    var selected=d.Where(x=>x.Cell.Selected).Select(x=>x.Number).Distinct(Cmp).ToArray();
    return d.Any(a=>Cmp.Equals(id,a.Number))&&(selected.Length!=1||Cmp.Equals(selected[0],id));
  }
  static void MergeArticles(Snapshot snapshot,List<AccessibleCell> cells,HashSet<int> seen){
    foreach(var e in cells){
      var m=Cell.Match(e.Name);int n;
      if(!m.Success||!Int32.TryParse(m.Groups[2].Value,out n))continue;
      string f=m.Groups[1].Value;
      if(!Cmp.Equals(f,"Lote/Serial")&&!Cmp.Equals(f,"Pendiente")&&!Cmp.Equals(f,"Recibido"))continue;
      Row r;
      if(!snapshot.Rows.TryGetValue(n,out r))snapshot.Rows[n]=r=new Row();
      if(Cmp.Equals(f,"Lote/Serial"))seen.Add(n);
      Set(r,f,e.Value);
    }
  }
  static bool ToTop(AutomationElement grid,IntPtr h,Func<List<AccessibleCell>,string> signature, CancellationToken ct){
    for(int i=0;i<60;i++){
      ct.ThrowIfCancellationRequested();var a=LegacyCells(grid);
      if(!Vertical(a))return true;
      var old=signature(a);
      if(!Wheel(h,grid,120))return false;
      Thread.Sleep(110);
      if(old==signature(LegacyCells(grid)))return true;
    }
    return false;
  }
  static Snapshot ReadArticles(AutomationElement win,AutomationElement state,AutomationElement docs,AutomationElement art,DocumentRow dr,List<AccessibleCell> first,CancellationToken ct) {
    var h=VerifiedHandle(win,art,"CGridArticulos");var snap=new Snapshot{Doc=dr.Number,Destination=dr.Destination};
    var seen=new HashSet<int>();var c=first;bool complete=true;
    if(Vertical(c)){
      complete=ToTop(art,h,ArticleSig,ct);
      c=LegacyCells(art);
    }
    for(int i=0;i<240;i++){
      ct.ThrowIfCancellationRequested();
      if(Draft(c))throw new InvalidOperationException("Hay artículos marcados para recibir. Se detuvo antes de cambiar de traslado.");
      MergeArticles(snap,c,seen);
      if(!Vertical(c))break;
      string old=ArticleSig(c);
      if(!Wheel(h,art,-120)){complete=false;break;}
      Thread.Sleep(110);var next=LegacyCells(art);
      if(old==ArticleSig(next)) {
        // Do not certify absence when there is a scroll bar but traversal did not advance.
        if(i==0)complete=false;
        break;
      }
      c=next;
      if(i==239)complete=false;
    }
    RequireTransit(state);
    if(!ConfirmDoc(docs,dr.Number))throw new InvalidOperationException("No pude volver a confirmar el traslado "+dr.Number+".");
    snap.Full=complete&&seen.Count>0&&Contiguous(seen)&&seen.Count==snap.Rows.Count;
    return snap;
  }
  static ScanResult Sweep(CancellationToken ct,IProgress<string> progress){
    var r=new ScanResult();
    try{
      progress.Report("Identificando la ventana En Tránsito…");
      var win=Window();var state=Find(win,"comboEstado");
      var docs=Find(win,"CGridDocumentos");var art=Find(win,"CGridArticulos");
      var hd=VerifiedHandle(win,docs,"CGridDocumentos");
      VerifiedHandle(win,art,"CGridArticulos");RequireTransit(state);
      RequireNoSearchFilter(docs);RequireNoSearchFilter(art);
      progress.Report("Leyendo las tablas de Documentos y Artículos…");
      var before=LegacyCells(art);
      if(Draft(before))throw new InvalidOperationException("Hay artículos marcados. Termina o cancela esa recepción antes de buscar.");
      var used=new HashSet<string>(Cmp);var deferredFirst="";string lastContent=null;var listed=new HashSet<string>(Cmp);var indices=new HashSet<int>();
      bool docsComplete=ToTop(docs,hd,x=>DocSig(DocRows(x)),ct);
      for(int page=0;page<240;page++){
        RequireTransit(state);ct.ThrowIfCancellationRequested();
        var nodes=LegacyCells(docs);var list=DocRows(nodes);
        if(list.Count==0)throw new InvalidOperationException("No encontré filas de traslados en la vista. Consulta En Tránsito y muestra N.º Traslado.");
        foreach(var dr in list){listed.Add(dr.Number);indices.Add(Int32.Parse(Cell.Match(dr.Cell.Name).Groups[2].Value));}
        r.Listed=listed.Count;
        for(int li=0;li<=list.Count;li++){
          if(li==list.Count&&deferredFirst=="")break;
          var saved=li==list.Count?list.FirstOrDefault(q=>Cmp.Equals(q.Number,deferredFirst)):list[li];
          if(saved==null)break;
          bool retry=li==list.Count;
          if(!retry&&!used.Add(saved.Number))continue;
          ct.ThrowIfCancellationRequested();
          var current=DocRows(LegacyCells(docs)).SingleOrDefault(x=>Cmp.Equals(x.Number,saved.Number));
          if(current==null){docsComplete=false;continue;}
          progress.Report("Revisando traslado "+current.Number+" ("+used.Count+")…");
          var old=LegacyCells(art);
          if(Draft(old))throw new InvalidOperationException("Hay artículos marcados para recibir. No se cambió de traslado.");
          var oldSignature=ArticleSig(old);
          ClickDoc(win,docs,current.Cell);
          List<AccessibleCell> loaded=null;
          for(int attempt=0;attempt<15;attempt++){
            ct.ThrowIfCancellationRequested();Thread.Sleep(attempt==0?200:130);
            if(!ConfirmDoc(docs,current.Number))continue;
            var now=LegacyCells(art);
            var fingerprint=ArticleSig(now);
            if(fingerprint==""||(list.Count>1&&(fingerprint==oldSignature||fingerprint==lastContent)))continue;
            Thread.Sleep(120);
            if(ConfirmDoc(docs,current.Number)&&ArticleSig(now)==ArticleSig(LegacyCells(art))){loaded=now;break;}
          }
          if(loaded==null){
            if(used.Count==1&&!retry)deferredFirst=current.Number;else docsComplete=false;
            continue;
          }
          if(retry)deferredFirst="";
          r.Captures.Add(ReadArticles(win,state,docs,art,current,loaded,ct));
          lastContent=ArticleSig(loaded);
        }
        var after=LegacyCells(docs);
        if(!Vertical(after))break;
        var oldPage=DocSig(DocRows(after));
        if(!Wheel(hd,docs,-120)){docsComplete=false;break;}
        Thread.Sleep(170);
        if(oldPage==DocSig(DocRows(LegacyCells(docs)))){if(page==0)docsComplete=false;break;}
        if(page==239)docsComplete=false;
      }
      r.Complete=docsComplete&&Contiguous(indices)&&r.Captures.Count==listed.Count&&r.Captures.All(x=>x.Full);
      if(!r.Complete)r.Warning="No se pudieron verificar todas las filas.";
    } catch(OperationCanceledException){r.Warning="Búsqueda cancelada.";}
      catch(Exception ex){r.Warning=ex.Message;}
    return r;
  }
  async Task Read(){
    if(!Parse(input.Text).Any(x=>x.Error==null)){status.Text="Pega al menos un serial completo.";return;}
    allChecked=false;realScan=false;history.Clear();ShowResults(); receive.Enabled=false;
    search.Enabled=demo.Enabled=clear.Enabled=input.Enabled=false;cancel.Enabled=true;
    scanCancel=new CancellationTokenSource();
    status.Text="Buscando en los traslados de tu sesión de General Ledger…";
    try{
      var tok=scanCancel.Token;var progress=new Progress<string>(msg=>{if(scanCancel!=null)status.Text=msg;});
      var r=await Task.Run(()=>Sweep(tok,progress));
      foreach(var snap in r.Captures)history[snap.Doc]=snap;
      allChecked=r.Complete;realScan=r.Complete;ShowResults();
      var dest=r.Captures.Select(x=>x.Destination).Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct(Cmp).ToArray();
      status.Text=(r.Complete?"Búsqueda completada. ":"Búsqueda parcial. ")+r.Captures.Count+
        " de "+r.Listed+" traslados detectados leídos."+(dest.Length>0?" Destino(s): "+String.Join(", ",dest)+".":"")+
        (r.Warning==""?"":" "+r.Warning);
    }catch(Exception ex){status.Text="No se completó la búsqueda. "+ex.Message;}
    finally{scanCancel.Dispose();scanCancel=null;search.Enabled=demo.Enabled=clear.Enabled=input.Enabled=true;cancel.Enabled=false;RefreshReceive();}
  }
  void ShowResults(){
    if(output.Columns.Count==0)return;
    output.Rows.Clear();
    foreach(var q in Parse(input.Text)){
      if(q.Error!=null){output.Rows.Add(q.Code,q.Error,"","","","");continue;}
      var hits=(from s in history.Values from r in s.Rows.Values where Cmp.Equals(r.Code,q.Code) select new Match{S=s,R=r}).ToList();
      if(hits.Count==0){output.Rows.Add(q.Code,history.Count==0?"Por buscar":allChecked?"No encontrado en la vista":"No visto (búsqueda parcial)","","","","");continue;}
      foreach(var hit in hits)output.Rows.Add(q.Code,hits.Count>1?"Revisar: varias coincidencias":State(hit.R),hit.S.Doc,hit.S.Destination,hit.R.Pending,hit.R.Received);
    }
  }
  static string State(Row r){
    decimal pending,received;
    bool p=Decimal.TryParse(r.Pending,NumberStyles.Number,Es,out pending);
    bool b=Decimal.TryParse(r.Received,NumberStyles.Number,Es,out received);
    if(p&&pending>0)return "Encontrado / pendiente";
    if(p&&pending==0&&b&&received>0)return "Encontrado / recibido";
    return "Encontrado / cantidad por verificar";
  }
  void Demo(){
    history.Clear();allChecked=true;realScan=false;
    var s=new Snapshot{Doc="DEMO",Destination="SEDE DE EJEMPLO",Full=true};
    s.Rows[0]=new Row{Code="000123",Pending="1,00",Received="0,00"};
    s.Rows[1]=new Row{Code="DEMO-Ñ001",Pending="0,00",Received="1,00"};
    history.Add(s.Doc,s);input.Text="000123\r\nDEMO-ñ001\r\nNO-APARECE\r\n1,23456E+12";ShowResults();status.Text="Ejemplo ficticio. No consulta ni modifica General Ledger.";
  }
  static bool SelfTest(){
    var parsed=Parse("| 000123 |\r\n| --- |\r\n'000123\tDEMO-Ñ001\r\ndemo-ñ001\r\n1,23456E+12\r\nABC,DEF");
    return parsed.Count==4&&parsed[0].Code=="000123"&&parsed[1].Code=="DEMO-Ñ001"&&parsed[2].Error=="Pega el número completo"&&parsed[3].Error=="Formato no reconocido"
      &&State(new Row{Pending="1,00",Received="0,00"})=="Encontrado / pendiente"
      &&State(new Row{Pending="0,00",Received="1,00"})=="Encontrado / recibido"
      &&State(new Row{Pending=""})=="Encontrado / cantidad por verificar"
      &&Cmp.Equals("S-Ñ001","s-ñ001")&&!Cmp.Equals("S-Ñ001","s-n001");
  }
}
