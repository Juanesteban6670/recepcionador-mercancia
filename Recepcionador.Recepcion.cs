using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

partial class Recepcionador {
  readonly Button receive=new Button {Text="Recibir traslado seleccionado…",AutoSize=true,Enabled=false};
  static bool previewOnly;
  bool receiptBusy, realScan, receiptUncertain;
  readonly HashSet<string> submitted=new HashSet<string>(Cmp);
  sealed class ReceiptPlan {
    public Snapshot Snapshot;
    public SortedDictionary<int,string> Items=new SortedDictionary<int,string>();
  }
  sealed class StockLine {
    public string Serial; public decimal Pending,Receiving,Received; public bool Selected;
    public AccessibleCell Check;
  }
  static bool Quantity(string s,out decimal q) {
    return Decimal.TryParse(s,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,Es,out q)&&q>=0;
  }
  static bool Eligible(Row row) {
    decimal p,r; return Quantity(row.Pending,out p)&&Quantity(row.Received,out r)&&p==1&&r==0;
  }
  static ReceiptPlan Plan(IEnumerable<Input> requested, IEnumerable<Snapshot> captures,string doc) {
    var source=captures.ToArray();
    var chosen=source.SingleOrDefault(s=>Cmp.Equals(s.Doc,doc));
    if(chosen==null||!chosen.Full||String.IsNullOrWhiteSpace(chosen.Destination))return null;
    var p=new ReceiptPlan {Snapshot=chosen};
    foreach(var q in requested.Where(x=>x.Error==null)){
      var hits=(from s in source from row in s.Rows where Cmp.Equals(row.Value.Code,q.Code)
              select new {Doc=s,Index=row.Key,Value=row.Value}).Take(2).ToArray();
      if(hits.Length==1&&hits[0].Doc==chosen&&Eligible(hits[0].Value))p.Items.Add(hits[0].Index,hits[0].Value.Code);
    }
    return p.Items.Count>0?p:null;
  }
  string SelectedResultDocument() {
    var row=output.CurrentRow;
    return row==null||row.Cells.Count<3?"":Convert.ToString(row.Cells[2].Value,CultureInfo.InvariantCulture);
  }
  void RefreshReceive() {
    receive.Enabled=!receiptBusy&&!receiptUncertain&&scanCancel==null&&realScan&&allChecked&&
      !submitted.Contains(SelectedResultDocument())&&Plan(Parse(input.Text),history.Values,SelectedResultDocument())!=null;
  }
  void ConfigureReceipt(FlowLayoutPanel bar) {
    bar.WrapContents=true;
    if(previewOnly)receive.Text="Validar traslado seleccionado…";
    bar.Controls.Add(receive);
    output.SelectionChanged+=(o,e)=>RefreshReceive();
    receive.Click+=async (o,e)=>await RegisterSelected();
  }
  async Task RegisterSelected() {
    if(receiptBusy||receiptUncertain||!realScan||!allChecked||scanCancel!=null)return;
    var doc=SelectedResultDocument();
    var plan=Plan(Parse(input.Text),history.Values,doc);
    if(plan==null||submitted.Contains(doc))return;
    string serials=String.Join(Environment.NewLine,plan.Items.Values);
    using(var dialog=new Form {Text=previewOnly?"Validación sin guardar":"Confirma la recepción",Width=510,Height=520,
      StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}) {
      var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};
      layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
      layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
      layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
      var lead=new Label{AutoSize=true,MaximumSize=new System.Drawing.Size(455,0),
        Text="Traslado "+doc+" | destino "+plan.Snapshot.Destination+"\n"+(previewOnly?"Solo se verificarán las filas; no se marcará ni se guardará. ":"Se guardará una unidad por serial ("+plan.Items.Count+" en total). ")+"Si aún no está activo, selecciona ese traslado en General Ledger antes de confirmar."};
      var list=new TextBox {Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=serials};
      var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
      var ok=new Button {Text=previewOnly?"Validar sin guardar":"Guardar recepción",AutoSize=true,DialogResult=DialogResult.OK};
      var back=new Button {Text="Cancelar",AutoSize=true,DialogResult=DialogResult.Cancel};
      actions.Controls.Add(back);actions.Controls.Add(ok);
      layout.Controls.Add(lead,0,0);layout.Controls.Add(list,0,1);layout.Controls.Add(actions,0,2);
      dialog.Controls.Add(layout);dialog.CancelButton=back;dialog.ActiveControl=back;
      if(dialog.ShowDialog(this)!=DialogResult.OK)return;
    }
    receiptBusy=true; realScan=false; receive.Enabled=false;
    search.Enabled=demo.Enabled=clear.Enabled=input.Enabled=false;
    status.Text="Comprobando traslado "+doc+" y la lista de seriales…";
    var result=new ReceiptRun();
    try{
      await Task.Run(()=>ApplyReceipt(plan,result,previewOnly));
      if(previewOnly){status.Text="Validación de lectura correcta: "+plan.Items.Count+" unidad(es) del traslado "+doc+". No se marcó ni guardó.";return;}
      status.Text="General Ledger recibió la orden de guardar "+plan.Items.Count+" unidad(es) del traslado "+doc+
        ". Verifica el comprobante y cierra la vista previa sin imprimir. Vuelve a buscar antes del siguiente traslado.";
    }catch(Exception ex){
      if(result.MayHaveMarked||result.SaveAttempted)receiptUncertain=true;
      if(result.SaveAttempted)submitted.Add(doc);
      status.Text=ex.Message+(result.SaveAttempted?
        " No repitas el guardado: verifica el comprobante o las cantidades en General Ledger.":
        result.MayHaveMarked?" No se intentó guardar. Revisa las selecciones o cancela el borrador en General Ledger antes de reiniciar este programa.":
        " No se modificó el inventario.");
    }finally{
      receiptBusy=false; search.Enabled=demo.Enabled=clear.Enabled=input.Enabled=true;
      RefreshReceive();
    }
  }
  sealed class ReceiptRun { public bool MayHaveMarked,SaveAttempted; }
  static void RequireSelectedDocument(AutomationElement docs,ReceiptPlan p) {
    var selected=DocRows(LegacyCells(docs)).Where(d=>d.Cell.Selected).ToArray();
    if(selected.Length!=1||!Cmp.Equals(selected[0].Number,p.Snapshot.Doc)||
        !Cmp.Equals(selected[0].Destination,p.Snapshot.Destination))
      throw new InvalidOperationException("No puedo confirmar el traslado y destino activos. Selecciona su celda N.º Traslado en General Ledger y vuelve a buscar.");
  }
  static string ReadField(List<AccessibleCell> cells,string field,int row) {
    var val=cells.SingleOrDefault(a=>Cmp.Equals(a.Name,field+" row "+row));
    if(val==null)throw new InvalidOperationException("No puedo leer todas las columnas de la fila "+row+".");
    return val.Value.Trim();
  }
  static StockLine ReadStock(List<AccessibleCell> cells,int row) {
    decimal p,a,r;
    var check=cells.SingleOrDefault(c=>Cmp.Equals(c.Name,"Sel row "+row));
    var s=check==null?"":check.Value.Trim();
    if((!Cmp.Equals(s,"Seleccionado")&&!Cmp.Equals(s,"No seleccionado"))||
      !Quantity(ReadField(cells,"Pendiente",row),out p)||
      !Quantity(ReadField(cells,"Recibir",row),out a)||
      !Quantity(ReadField(cells,"Recibido",row),out r))
      throw new InvalidOperationException("No pude verificar casillas y cantidades de la fila "+row+".");
    return new StockLine {Serial=ReadField(cells,"Lote/Serial",row),Pending=p,Receiving=a,Received=r,
      Selected=Cmp.Equals(s,"Seleccionado"),Check=check};
  }
  static bool MatchesDraft(StockLine a,Row original,bool marked) {
    decimal p,r;
    return Cmp.Equals(a.Serial,original.Code)&&Quantity(original.Pending,out p)&&Quantity(original.Received,out r)&&
      a.Received==r&&a.Receiving==(marked?1:0)&&a.Selected==marked&&a.Pending==(marked?0:p)&&(!marked||(p==1&&r==0));
  }
  static int[] VisibleSerialRows(List<AccessibleCell> nodes) {
    return nodes.Where(n=>n.Name.StartsWith("Lote/Serial row ",StringComparison.OrdinalIgnoreCase))
      .Select(n=>Int32.Parse(Cell.Match(n.Name).Groups[2].Value,CultureInfo.InvariantCulture)).ToArray();
  }
  static void WalkForReceipt(AutomationElement win,AutomationElement art,ReceiptPlan p,HashSet<int> marked,
      Func<int,StockLine,bool> action) {
    var handle=VerifiedHandle(win,art,"CGridArticulos");
    object raw;
    int expected=p.Snapshot.Rows.Count; int? count=null;
    if(art.TryGetCurrentPattern(GridPattern.Pattern,out raw))count=((GridPattern)raw).Current.RowCount;
    if(count.HasValue&&count.Value!=expected)throw new InvalidOperationException("Cambió el número de artículos. Vuelve a buscar.");
    var seen=new HashSet<int>();
    var initial=LegacyCells(art);
    if(!count.HasValue&&Vertical(initial))
      throw new InvalidOperationException("No puedo comprobar el total de filas de la tabla. Amplía Artículos hasta que se vean todas, o recibe este traslado manualmente.");
    if(Vertical(initial)&&!ToTop(art,handle,ArticleSig,CancellationToken.None))
      throw new InvalidOperationException("No pude volver al inicio de Artículos.");
    for(int page=0;page<240;page++){
      var cells=LegacyCells(art);
      var rows=VisibleSerialRows(cells);
      if(rows.Length==0||rows.Distinct().Count()!=rows.Length)
        throw new InvalidOperationException("No pude comprobar las filas visibles del traslado.");
      if(!count.HasValue&&(Vertical(cells)||rows.Length!=expected))
        throw new InvalidOperationException("No puedo comprobar que todos los artículos estén a la vista.");
      foreach(var i in rows){
        Row original;
        if(!p.Snapshot.Rows.TryGetValue(i,out original))
          throw new InvalidOperationException("Cambió la lista de artículos. Vuelve a buscar.");
        var line=ReadStock(cells,i);
        if(!MatchesDraft(line,original,marked.Contains(i)))
          throw new InvalidOperationException("Las selecciones o cantidades no coinciden con la revisión. No se guardará.");
        seen.Add(i);
        if(action!=null&&action(i,line))return;
      }
      if(seen.Count==expected)return;
      var sig=ArticleSig(cells);
      if(!Wheel(handle,art,-120))break;
      Thread.Sleep(160);
      if(sig==ArticleSig(LegacyCells(art)))break;
    }
    throw new InvalidOperationException("No pude verificar todos los artículos. No se guardará.");
  }
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint command);
  static void Front(IntPtr top) {
    if(GetForegroundWindow()!=top){
      SetForegroundWindow(top);
      for(int i=0;i<10&&GetForegroundWindow()!=top;i++)Thread.Sleep(50);
    }
    if(GetForegroundWindow()!=top)throw new InvalidOperationException("General Ledger no quedó al frente. No se presionó ningún botón.");
  }
  static void PhysicalClick(IntPtr top,IntPtr expected,PointN pt,Action validate) {
    PointN old,position;
    if(GetForegroundWindow()!=top||!GetCursorPos(out old)||!SetCursorPos(pt.X,pt.Y))
      throw new InvalidOperationException("Cambió la ventana activa. Se detuvo la recepción.");
    try {
      validate();
      var at=WindowFromPoint(pt);
      if(GetForegroundWindow()!=top||at==IntPtr.Zero||
          (expected!=IntPtr.Zero&&at!=expected&&!IsChild(expected,at))||
          GetAncestor(at,2)!=top||!GetCursorPos(out position)||position.X!=pt.X||position.Y!=pt.Y)
        throw new InvalidOperationException("El control esperado dejó de estar visible. Se detuvo la recepción.");
      mouse_event(2,0,0,0,UIntPtr.Zero);mouse_event(4,0,0,0,UIntPtr.Zero);
    } finally {SetCursorPos(old.X,old.Y);}
  }
  static bool ExpectedRole(ControlType type,bool navigation) {
    return navigation?type==ControlType.Hyperlink:type==ControlType.Button;
  }
  static AutomationElement NamedButton(AutomationElement owner,string text) {
    bool navigation=Cmp.Equals(text,"Recibir Traslado")&&Cmp.Equals(AxName(owner),"CMI Traslados entre Dependencias");
    var scope=navigation?Find(owner,"navBarControl1"):owner;
    if(scope==null)return null;
    var matches=scope.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,text))
      .Cast<AutomationElement>().Where(e=>!e.Current.IsOffscreen&&e.Current.IsEnabled&&
        e.Current.ProcessId==owner.Current.ProcessId&&ExpectedRole(e.Current.ControlType,navigation)).ToArray();
    return matches.Length==1?matches[0]:null;
  }
  static void ClickButton(AutomationElement owner,string text,Action validate) {
    var b=NamedButton(owner,text);
    if(b==null)throw new InvalidOperationException("No pude identificar el botón «"+text+"» de General Ledger.");
    IntPtr top=new IntPtr(owner.Current.NativeWindowHandle);
    if(top==IntPtr.Zero)throw new InvalidOperationException("No pude verificar la ventana de General Ledger.");
    var bounds=b.Current.BoundingRectangle;
    if(bounds.IsEmpty||bounds.Width<5||bounds.Height<5)throw new InvalidOperationException("El botón «"+text+"» no está visible.");
    var pt=new PointN((int)(bounds.Left+bounds.Width/2),(int)(bounds.Top+bounds.Height/2));
    PhysicalClick(top,new IntPtr(b.Current.NativeWindowHandle),pt,()=>{
      validate();
      var fresh=NamedButton(owner,text);
      if(fresh==null||!fresh.Equals(b)||!fresh.Current.BoundingRectangle.Contains(pt.X,pt.Y))
        throw new InvalidOperationException("Cambió el botón «"+text+"». No lo presioné.");
    });
  }
  static AutomationElement ForegroundReceiptDialog(AutomationElement win) {
    var top=GetForegroundWindow(); var parent=new IntPtr(win.Current.NativeWindowHandle);
    if(top==IntPtr.Zero||parent==IntPtr.Zero||top==parent)return null;
    if(GetWindow(top,4)!=parent)return null; // expected native owner, not any dialog from the same process
    var modal=AutomationElement.FromHandle(top);
    if(modal.Current.ProcessId!=win.Current.ProcessId||modal.Current.ControlType!=ControlType.Window||
      !Cmp.Equals(AxName(modal),"Recibir Traslado")||NamedButton(modal,"Guardar")==null||NamedButton(modal,"Salir")==null)return null;
    return modal;
  }
  static void ApplyReceipt(ReceiptPlan p,ReceiptRun result,bool dryRun) {
    var win=Window(); var state=Find(win,"comboEstado"); var docs=Find(win,"CGridDocumentos");var art=Find(win,"CGridArticulos");
    var handle=VerifiedHandle(win,art,"CGridArticulos"); VerifiedHandle(win,docs,"CGridDocumentos");
    var root=new IntPtr(win.Current.NativeWindowHandle);
    Front(root);
    Action validate=()=>{RequireTransit(state);RequireNoSearchFilter(docs);RequireNoSearchFilter(art);RequireSelectedDocument(docs,p);};
    validate();
    var marked=new HashSet<int>();
    WalkForReceipt(win,art,p,marked,null);
    if(NamedButton(win,"Recibir Traslado")==null)
      throw new InvalidOperationException("No pude identificar el enlace de recepción de General Ledger.");
    if(dryRun)return;
    foreach(var index in p.Items.Keys){
      validate();
      WalkForReceipt(win,art,p,marked,(i,line)=>{
        if(i!=index)return false;
        int x,y,w,h;
        line.Check.Owner.accLocation(out x,out y,out w,out h,line.Check.ChildId);
        var pt=new PointN(x+w/2,y+h/2);
        if(w<5||h<5||!art.Current.BoundingRectangle.Contains(pt.X,pt.Y))
          throw new InvalidOperationException("La casilla del serial "+p.Items[i]+" no está visible.");
        PhysicalClick(root,handle,pt,()=>{
          validate();
          var now=ReadStock(LegacyCells(art),i);
          int xx,yy,ww,hh;now.Check.Owner.accLocation(out xx,out yy,out ww,out hh,now.Check.ChildId);
          if(!MatchesDraft(now,p.Snapshot.Rows[i],false)||!Cmp.Equals(now.Serial,p.Items[i])||
              ww<5||hh<5||xx+ww/2!=pt.X||yy+hh/2!=pt.Y)
            throw new InvalidOperationException("Cambió la fila del serial "+p.Items[i]+".");
          result.MayHaveMarked=true;
        });
        return true;
      });
      Thread.Sleep(125);
      if(!MatchesDraft(ReadStock(LegacyCells(art),index),p.Snapshot.Rows[index],true))
        throw new InvalidOperationException("No pude verificar la cantidad marcada para "+p.Items[index]+".");
      marked.Add(index);
    }
    WalkForReceipt(win,art,p,marked,null);
    ClickButton(win,"Recibir Traslado",validate);
    AutomationElement modal=null;
    for(int k=0;k<20&&modal==null;k++){Thread.Sleep(120);modal=ForegroundReceiptDialog(win);}
    if(modal==null)throw new InvalidOperationException("No pude verificar el diálogo de recepción.");
    ClickButton(modal,"Guardar",()=>{
      var fresh=ForegroundReceiptDialog(win);
      if(fresh==null||!fresh.Equals(modal))throw new InvalidOperationException("El diálogo esperado cambió.");
      result.SaveAttempted=true;
    });
    for(int k=0;k<35;k++){
      Thread.Sleep(150);
      var foreground=GetForegroundWindow();
      if(foreground==IntPtr.Zero||foreground==root)continue;
      var preview=AutomationElement.FromHandle(foreground);
      if(preview.Current.ProcessId==win.Current.ProcessId&&Cmp.Equals(AxName(preview),"Vista previa"))
        return;
    }
    throw new InvalidOperationException("Pulsé Guardar, pero no pude confirmar que se abriera el comprobante.");
  }
  static bool ReceiptSelfTest() {
    if(!ExpectedRole(ControlType.Hyperlink,true)||ExpectedRole(ControlType.Button,true)||
      !ExpectedRole(ControlType.Button,false)||ExpectedRole(ControlType.Hyperlink,false))return false;
    var a=new Snapshot {Doc="001",Destination="SEDE DE PRUEBA",Full=true};
    var b=new Snapshot {Doc="002",Destination="OTRA SEDE",Full=true};
    a.Rows.Add(0,new Row {Code="0001",Pending="1,00",Received="0,00"});
    a.Rows.Add(1,new Row {Code="0002",Pending="1,00",Received="0,00"});
    a.Rows.Add(2,new Row {Code="0003",Pending="0,00",Received="1,00"});
    a.Rows.Add(3,new Row {Code="0004",Pending="2,00",Received="0,00"});
    b.Rows.Add(0,new Row {Code="0002",Pending="1,00",Received="0,00"});
    var requests=Parse("0001\r\n0002\r\n0003\r\n0004\r\n0005\r\n1,23E+6");
    var plan=Plan(requests,new[]{a,b},"001");
    if(plan==null||plan.Items.Count!=1||plan.Items[0]!="0001"||Plan(requests,new[]{a,b},"002")!=null)return false;
    var line=new StockLine {Serial="0001",Pending=1};
    if(!MatchesDraft(line,a.Rows[0],false)||MatchesDraft(line,a.Rows[0],true))return false;
    line.Selected=true;line.Receiving=1;line.Pending=0;
    if(!MatchesDraft(line,a.Rows[0],true)||MatchesDraft(line,a.Rows[0],false)||MatchesDraft(line,a.Rows[1],true))return false;
    line.Receiving=2;
    if(MatchesDraft(line,a.Rows[0],true))return false;
    a.Full=false;
    return Plan(requests,new[]{a,b},"001")==null;
  }
}
