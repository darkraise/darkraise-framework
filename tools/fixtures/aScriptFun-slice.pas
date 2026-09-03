// Excerpt of aScriptFun.pas: six registrations plus the bodies behind them, and one
// commented-out registration that must NOT be picked up.
  va.Add('ChangeState',vtExternFun).VExternFun:=SF_ChangeState;
  va.Add('Dist',vtExternFun).VExternFun:=SF_Dist;
  va.Add('GRun',vtExternFun).VExternFun:=SF_GRun;
  //va.Add('HaveCommunicator',vtExternFun).VExternFun:=SF_HaveCommunicator;
  va.Add('ShipMoney',vtExternFun).VExternFun:=SF_ShipMoney;
  va.Add('OrphanFn',vtExternFun).VExternFun:=SF_OrphanFn;
  va.Add('DefaultArgs',vtExternFun).VExternFun:=SF_DefaultArgs;

procedure SF_ChangeState(av:array of TVarEC; code:TCodeEC);
var st:ScriptSnapState;
    ship:TShip;
    no,i:integer;
begin
    if High(av)<1 then raise Exception.Create('Error.Script ChangeState');

    if av[1].VType<>vtStr then no:=av[1].VInt
    else begin
      for no:=0 to GScriptCur.FState.Count-1 do
        if TScriptState(GScriptCur.FState[no]).FName = av[1].VStr then break;

      if no>=GScriptCur.FState.Count then raise Exception.Create('Error.Script ChangeState '+av[1].VStr);
    end;

    st:=ScriptSnap();

    if High(av)>=2 then ship:=TShip(av[2].VDW) else ship:=GScriptCur.FCurScriptShip;
    GScriptCur.ChangeState(SctiptGetSS(ship,GScriptCur),no);

    ScriptUnSnap(st);
end;

procedure SF_Dist(av:array of TVarEC; code:TCodeEC);
var
  obj: TObject;
  pos1,pos2: TPos;
begin
  if(High(av) < 2) then raise Exception.Create('Error.Script Dist');
  av[0].VInt:=0;
  // body truncated: the remaining 1.7 KB resolve the two operands and never guard the arity again.
end;

procedure SF_GRun(av:array of TVarEC; code:TCodeEC);
begin
  GScriptGlobalRun:=true;
end;

procedure SF_ShipMoney(av:array of TVarEC; code:TCodeEC);
var
    ship:TShip;
begin
    if High(av)<1 then raise Exception.Create('Error.Script ShipMoney');
    ship:=TShip(av[1].VDW);
    av[0].VInt:=ship.SMoney;
    if High(av)>=2 then begin
        ship.SMoney:=max(0,av[2].VInt);
    end;
end;

procedure SF_OrphanFn(av:array of TVarEC; code:TCodeEC);
begin
  GScriptSomething:=true;
end;

procedure SF_DefaultArgs(av:array of TVarEC; code:TCodeEC);
var a,b:integer;
begin
    if High(av)<1 then raise Exception.Create('Error.Script DefaultArgs');
    if High(av)<2 then a:=0 else a:=av[2].VInt;
    if High(av)<3 then b:=0 else b:=av[3].VInt;
    av[0].VInt:=av[1].VInt+a+b;
end;
