namespace Darkraise.Tests.Web.Bindings;

// FormData by hand and from a form. Each answer is Chrome 150's.
[Trait("Category", "Webview")]
public sealed class FormDataTests
{
    private const string Form =
        "<form id=f><input name=t value=one><input value=noname><input name=e value=\"\"><input name=dis disabled value=x><input type=checkbox name=c checked><input type=checkbox name=c value=v2 checked><input type=checkbox name=c value=no><input type=radio name=r value=a><input type=radio name=r value=b checked><input type=hidden name=_charset_ value=q><input type=hidden name=h value=hid><select name=s><option value=1>One<option selected>Two  x<option disabled>Three</select><select name=m multiple><option selected>A<option selected disabled>B<optgroup disabled><option selected>C</optgroup><option selected value=d>D</select><textarea name=ta>\nl1\nl2</textarea><input type=file name=fi><button name=b value=bv>Go</button><input type=submit name=sb value=sv><input type=image name=im id=im><input type=image id=im2><button type=button name=bb value=q></button><output name=o>out</output><fieldset disabled><legend><input name=leg value=l></legend><input name=infs value=z></fieldset><input name=ro readonly value=ro><input type=range name=rg><input type=color name=co><input type=number name=nu value=x4><object name=ob></object><input type=reset name=rs value=q></form><input name=out form=f value=outer>";

    [Theory]
    [InlineData(
        "[...new FormData(f)].map(([k,v])=>k+'='+(v instanceof File?`File(${v.name},${v.size},${v.type})`:v)).join('&')",
        "t=one&e=&c=on&c=v2&r=b&_charset_=UTF-8&h=hid&s=Two x&m=A&m=d&ta=l1\nl2&fi=File(,0,application/octet-stream)&leg=l&ro=ro&rg=50&co=#000000&nu=&out=outer"
    )]
    [InlineData(
        "[...new FormData(f,f.elements.b)].map(([k])=>k).join()",
        "t,e,c,c,r,_charset_,h,s,m,m,ta,fi,b,leg,ro,rg,co,nu,out"
    )]
    [InlineData("[...new FormData(f,im)].filter(([k])=>k.startsWith('im')).join(';')", "im.x,0;im.y,0")]
    [InlineData("[...new FormData(f,im2)].filter(([k])=>k=='x'||k=='y').join(';')", "x,0;y,0")]
    [InlineData("new FormData(f,null).get('t')", "one")]
    [InlineData("new FormData(undefined).has('a')", "false")]
    [InlineData(
        "(l=>{f.addEventListener('formdata',e=>{l.push(e.constructor.name,e.bubbles,e.cancelable,e.isTrusted);e.formData.append('added','1');try{new FormData(f)}catch(x){l.push(x.name+': '+x.message)}},{once:true});const d=new FormData(f);return l.join()+d.get('added')})([])",
        "FormDataEvent,true,false,true,InvalidStateError: Failed to construct 'FormData': The form is constructing entry list.1"
    )]
    public void A_forms_data_is_what_it_would_send(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Form);
        Assert.Equal(expected, page.Eval(source));
    }

    [Fact]
    public void What_the_user_typed_and_a_script_chose_is_sent()
    {
        using Scripted.Page page = Scripted.Open(Form);
        page.Eval("(f.elements.t.value = 'typed', f.elements.s.selectedIndex = 0, f.elements.c[1].checked = false)");
        Assert.Equal("typed 1 on", page.Eval("(d => [d.get('t'), d.get('s'), d.getAll('c')].join(' '))(new FormData(f))"));
    }

    [Theory]
    [InlineData(
        "new FormData(f,f.elements.t)",
        "TypeError: Failed to construct 'FormData': The specified element is not a submit button."
    )]
    [InlineData(
        "new FormData(f,document.createElement('button'))",
        "NotFoundError: Failed to construct 'FormData': The specified element is not owned by this form element."
    )]
    [InlineData("new FormData('x')", "TypeError: Failed to construct 'FormData': parameter 1 is not of type 'HTMLFormElement'.")]
    [InlineData("new FormData(null)", "TypeError: Failed to construct 'FormData': parameter 1 is not of type 'HTMLFormElement'.")]
    [InlineData(
        "new FormData(document.body)",
        "TypeError: Failed to construct 'FormData': parameter 1 is not of type 'HTMLFormElement'."
    )]
    [InlineData(
        "new FormData().append('a')",
        "TypeError: Failed to execute 'append' on 'FormData': 2 arguments required, but only 1 present."
    )]
    [InlineData(
        "new FormData().append('a','b','c')",
        "TypeError: Failed to execute 'append' on 'FormData': parameter 2 is not of type 'Blob'."
    )]
    [InlineData(
        "new FormData().set('a','b',undefined)",
        "TypeError: Failed to execute 'set' on 'FormData': parameter 2 is not of type 'Blob'."
    )]
    [InlineData(
        "new FormData().get()",
        "TypeError: Failed to execute 'get' on 'FormData': 1 argument required, but only 0 present."
    )]
    public void What_is_no_form_data_is_refused(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Form);
        Assert.Equal(expected, page.Throws(source));
    }

    [Theory]
    [InlineData(
        "(d=>{d.append('a',1);d.append('a','2');d.append('b','\\ud800');d.append('c',new Blob(['x'],{type:'q/r'}));d.append('d',new Blob(['x']),'n.txt');d.append('e',new File(['xx'],'f.txt',{lastModified:5}));d.append('g',new File(['xx'],'f.txt',{lastModified:5}),'z');return [...d].map(([k,v])=>k+'='+(v instanceof File?`File(${v.name},${v.size},${v.type},${v.lastModified==5})`:escape(v))).join('&')})(new FormData)",
        "a=1&a=2&b=%uFFFD&c=File(blob,1,q/r,false)&d=File(n.txt,1,,false)&e=File(f.txt,2,,true)&g=File(z,2,,true)"
    )]
    [InlineData(
        "(d=>{d.append('a',1);d.append('b',2);d.append('a',3);d.set('a',9);d.set('z',0);const r=[...d].join(';');d.delete('a');return r+'#'+[...d.keys()]+'#'+[...d.values()]+'#'+d.get('q')+'#'+d.getAll('b').length+d.has('b')+d.has('a')})(new FormData)",
        "a,9;b,2;z,0#b,z#2,0#null#1truefalse"
    )]
    [InlineData(
        "(d=>{d.append('a',1);d.append('b','x y&');d.append('c',new File([],'n'));return new URLSearchParams(d)+''})(new FormData)",
        "a=1&b=x+y%26&c=%5Bobject+File%5D"
    )]
    [InlineData(
        "(d=>{d.append('a',1);const l=[];d.forEach(function(v,k,o){l.push(v,k,o===d,this.q)},{q:7});return l.join()})(new FormData)",
        "1,a,true,7"
    )]
    [InlineData(
        "[FormData.prototype[Symbol.iterator]===FormData.prototype.entries,Object.prototype.toString.call(new FormData().keys()),Object.prototype.toString.call(new FormData)].join()",
        "true,[object FormData Iterator],[object FormData]"
    )]
    [InlineData(
        "(d=>{const a=new File(['x'],'k');d.append('a',a);const b=new Blob(['x']);d.append('b',b);return [d.get('a')===a,d.get('b')===b,d.get('b')===d.get('b')].join()})(new FormData)",
        // Chrome wraps the bytes in a new File at each get; the standard keeps one, as here.
        "true,false,true"
    )]
    public void Form_data_is_filled_by_hand(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, page.Eval(source));
    }
}
