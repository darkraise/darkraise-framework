namespace Darkraise.Tests.Web.Forms;

// Written by Chrome 150: a control's markup, whether it is validated (W) and valid (V), its faults, its message and the
// pseudo-classes of forms it matches.
internal static class FieldValidityChromeCases
{
    internal const string Controls = """
        <input> => WV  [] optional valid read-write
        <input required> => W valueMissing [Please fill out this field.] required invalid read-write
        <input required value=a> => WV  [] required valid read-write
        <input required type=hidden> => .V  [] optional read-only
        <input required disabled> => .V  [] required read-only
        <input required readonly> => .V  [] required read-only
        <input required type=range> => WV  [] optional valid read-only in-range
        <input required type=color> => WV  [] optional valid read-only
        <input required type=button> => .V  [] optional read-only
        <input type=submit required> => WV  [] optional valid read-only
        <input type=reset> => .V  [] optional read-only
        <input type=image> => .V  [] optional read-only
        <input type=email value=a> => W typeMismatch [Please include an '@' in the email address. 'a' is missing an '@'.] optional invalid read-write
        <input type=email value="a@b"> => WV  [] optional valid read-write
        <input type=email value="a@b.c, d"> => W typeMismatch [A part following '@' should not contain the symbol ','.] optional invalid read-write
        <input type=email multiple value="a@b.c, d@e"> => WV  [] optional valid read-write
        <input type=email multiple value="a@b,,c@d"> => W typeMismatch [Please enter a non-empty email address.] optional invalid read-write
        <input type=email value="a@-b"> => W typeMismatch [Please enter an email address.] optional invalid read-write
        <input type=email value="a b@c.d"> => W typeMismatch [A part followed by '@' should not contain the symbol ' '.] optional invalid read-write
        <input type=email value="@c.d"> => W typeMismatch [Please enter a part followed by '@'. '@c.d' is incomplete.] optional invalid read-write
        <input type=email value="a@"> => W typeMismatch [Please enter a part following '@'. 'a@' is incomplete.] optional invalid read-write
        <input type=email value="a@b@c"> => W typeMismatch [A part following '@' should not contain the symbol '@'.] optional invalid read-write
        <input type=email value="a@b..c"> => W typeMismatch ['.' is used at a wrong position in 'b..c'.] optional invalid read-write
        <input type=email value=" a@b.c "> => WV  [] optional valid read-write
        <input type=url value=x> => W typeMismatch [Please enter a URL.] optional invalid read-write
        <input type=url value="http:x"> => WV  [] optional valid read-write
        <input type=url value="http://a b"> => WV  [] optional valid read-write
        <input type=url value="mailto:x"> => WV  [] optional valid read-write
        <input type=url value="https://a.b/c"> => WV  [] optional valid read-write
        <input pattern="[a-z]+" value=A1> => W patternMismatch [Please match the requested format.] optional invalid read-write
        <input pattern="[a-z]+" value=ab> => WV  [] optional valid read-write
        <input pattern="a|b" value=ab> => W patternMismatch [Please match the requested format.] optional invalid read-write
        <input pattern="[" value=a> => WV  [] optional valid read-write
        <input pattern="a" value=""> => WV  [] optional valid read-write
        <input pattern="x" title="Only x" value=y> => W patternMismatch [Please match the requested format.] optional invalid read-write
        <input type=number pattern=a value=5> => WV  [] optional valid read-write
        <input type=email multiple pattern="a.*" value="a@b,c@d"> => W patternMismatch [Please match the requested format.] optional invalid read-write
        <input maxlength=2 value=abc> => WV  [] optional valid read-write
        <input minlength=5 value=abc> => WV  [] optional valid read-write
        <textarea maxlength=2>abc</textarea> => WV  [] optional valid read-write
        <textarea required></textarea> => W valueMissing [Please fill out this field.] required invalid read-write
        <textarea required readonly></textarea> => .V  [] required read-only
        <textarea placeholder=x></textarea> => WV  [] placeholder-shown optional valid read-write
        <textarea placeholder=x>v</textarea> => WV  [] optional valid read-write
        <input type=number min=5 value=3> => W rangeUnderflow [Value must be greater than or equal to 5.] optional invalid read-write out-of-range
        <input type=number max=5 value=7> => W rangeOverflow [Value must be less than or equal to 5.] optional invalid read-write out-of-range
        <input type=number min=5 max=9 value=7> => WV  [] optional valid read-write in-range
        <input type=number min=0 step=2 value=3> => W stepMismatch [Please enter a valid value. The two nearest valid values are 2 and 4.] optional invalid read-write in-range
        <input type=number min=0 step=0.1 value=0.3> => WV  [] optional valid read-write in-range
        <input type=number value=1.5> => WV  [] optional valid read-write
        <input type=number step=any value=1.5> => WV  [] optional valid read-write
        <input type=number> => WV  [] optional valid read-write in-range
        <input type=number min=1> => WV  [] optional valid read-write in-range
        <input type=number min=1 value=x> => WV  [] optional valid read-write in-range
        <input type=number min=1 readonly value=0> => . rangeUnderflow [] optional read-only
        <input type=number min=9 max=5 value=7> => W rangeUnderflow,rangeOverflow [Minimum value (9) must be less than the maximum value (5).] optional invalid read-write out-of-range
        <input type=number min=0 step=5 value=13> => W stepMismatch [Please enter a valid value. The two nearest valid values are 10 and 15.] optional invalid read-write in-range
        <input type=range min=5 value=3> => WV  [] optional valid read-only in-range
        <input type=range> => WV  [] optional valid read-only in-range
        <input type=date min=2024-01-05 value=2024-01-03> => W rangeUnderflow [Value must be 01/05/2024 or later.] optional invalid read-write out-of-range
        <input type=date max=2024-01-05 value=2024-01-07> => W rangeOverflow [Value must be 01/05/2024 or earlier.] optional invalid read-write out-of-range
        <input type=date step=7 min=2024-01-01 value=2024-01-05> => W stepMismatch [Please enter a valid value. The two nearest valid values are 01/01/2024 and 01/08/2024.] optional invalid read-write in-range
        <input type=time min=10:00 value=09:00> => W rangeUnderflow [Value must be 10:00 AM or later.] optional invalid read-write out-of-range
        <input type=time min=22:00 max=06:00 value=12:00> => W rangeUnderflow,rangeOverflow [Value must be between 10:00 PM and 6:00 AM.] optional invalid read-write out-of-range
        <input type=month min=2024-05 value=2024-03> => W rangeUnderflow [Value must be May 2024 or later.] optional invalid read-write out-of-range
        <input type=week max=2024-W05 value=2024-W09> => W rangeOverflow [Value must be Week 05, 2024 or earlier.] optional invalid read-write out-of-range
        <input type=datetime-local min=2024-01-05T10:00 value=2024-01-05T09:00> => W rangeUnderflow [Value must be 01/05/2024, 10:00 AM or later.] optional invalid read-write out-of-range
        <input type=time value=10:00:30> => WV  [] optional valid read-write
        <input type=date required> => W valueMissing [Please fill out this field.] required invalid read-write in-range
        <input type=checkbox required> => W valueMissing [Please check this box if you want to proceed.] required invalid read-only
        <input type=checkbox required checked> => WV  [] required valid read-only default
        <input type=radio required> => WV  [] required valid read-only indeterminate
        <input type=radio name=a required checked> => WV  [] required valid read-only default
        <input type=file required> => W valueMissing [Please select a file.] required invalid read-only
        <select required><option value="">c<option>a</select> => W valueMissing [Please select an item in the list.] required invalid read-only
        <select required><option>c<option>a</select> => WV  [] required valid read-only
        <select required multiple><option>c<option>a</select> => W valueMissing [Please select an item in the list.] required invalid read-only
        <select required><option value="" selected>c<option>a</select> => W valueMissing [Please select an item in the list.] required invalid read-only
        <select required size=3><option value="">c<option>a</select> => W valueMissing [Please select an item in the list.] required invalid read-only
        <select required><option disabled selected value="">c<option>a</select> => W valueMissing [Please select an item in the list.] required invalid read-only
        <select required><optgroup><option value="">c</optgroup></select> => WV  [] required valid read-only
        <select></select> => WV  [] optional valid read-only
        <select required></select> => W valueMissing [Please select an item in the list.] required invalid read-only
        <button>b</button> => WV  [] optional valid read-only
        <button type=button>b</button> => .V  [] optional read-only
        <button disabled>b</button> => .V  [] optional read-only
        <output>o</output> => .V  [] read-only
        <fieldset></fieldset> => .V  [] valid read-only
        <fieldset><input required></fieldset> => .V  [] invalid read-only
        <form></form> => - [-] valid read-only
        <form><input required></form> => - [-] invalid read-only
        <form><button>a</button></form> => - [-] valid read-only
        <input placeholder=x> => WV  [] placeholder-shown optional valid read-write
        <input placeholder=""> => WV  [] placeholder-shown optional valid read-write
        <input placeholder=x value=v> => WV  [] optional valid read-write
        <input placeholder=x type=number> => WV  [] placeholder-shown optional valid read-write in-range
        <input placeholder=x type=checkbox> => WV  [] optional valid read-only
        <input placeholder=x type=date> => WV  [] optional valid read-write in-range
        <input placeholder=x type=password> => WV  [] placeholder-shown optional valid read-write
        <input placeholder=x type=range> => WV  [] optional valid read-only in-range
        <input placeholder=x type=file> => WV  [] optional valid read-only
        <input placeholder=x type=foo> => WV  [] placeholder-shown optional valid read-write
        <div></div> => - [-] read-only
        <div contenteditable></div> => - [-] read-write
        <div contenteditable=false></div> => - [-] read-only
        <div contenteditable=plaintext-only></div> => - [-] read-write
        <div contenteditable=x></div> => - [-] read-only
        <details></details> => - [-] read-only
        <details open></details> => - [-] read-only open
        <dialog open></dialog> => - [-] read-only open
        <dialog></dialog> => - [-] read-only
        <input checked type=checkbox> => WV  [] optional valid read-only default
        <input type=file> => WV  [] optional valid read-only
        <input type=password readonly> => .V  [] optional read-only
        <input type=checkbox> => WV  [] optional valid read-only
        <progress></progress> => - [-] read-only indeterminate
        <datalist><input required></datalist> => . valueMissing [] required read-write
        <fieldset disabled><input required></fieldset> => .V  [] required read-only
        <div open></div> => - [-] read-only
        """;

    // The same without the states.
    internal const string Messages = """
        <input type=number min=0 max=6 step=4 value=5> => stepMismatch [Please enter a valid value. The nearest valid value is 4.]
        <input type=number min=0 max=6 step=4 value=5.5> => stepMismatch [Please enter a valid value. The nearest valid value is 4.]
        <input type=number min=0 max=3 step=4 value=2> => stepMismatch [Please enter a valid value. The nearest valid value is 0.]
        <input type=number min=0 step=0.1 value=0.25> => stepMismatch [Please enter a valid value. The two nearest valid values are 0.2 and 0.3.]
        <input type=number value=1.5 min=0.5 step=3> => stepMismatch [Please enter a valid value. The two nearest valid values are 0.5 and 3.5.]
        <input type=time step=60 min=10:00 value=10:00:30> => stepMismatch [Please enter a valid value. The two nearest valid values are 10:00 AM and 10:01 AM.]
        <input type=time min=22:00 max=06:00 value=12:00 step=7> => rangeUnderflow,rangeOverflow,stepMismatch [Value must be between 10:00:00 PM and 6:00:00 AM.]
        <input type=month step=5 min=2024-01 value=2024-03> => stepMismatch [Please enter a valid value. The two nearest valid values are January 2024 and June 2024.]
        <input type=week step=2 min=2024-W01 value=2024-W02> => stepMismatch [Please enter a valid value. The two nearest valid values are Week 01, 2024 and Week 03, 2024.]
        <input type=datetime-local min=2024-01-01T00:00 value=2024-01-01T00:00:01> => stepMismatch [Please enter a valid value. The two nearest valid values are 01/01/2024, 12:00 AM and 01/01/2024, 12:01 AM.]
        <input type=date min=2024-01-05 max=2024-01-01 value=2024-01-03> => rangeUnderflow,rangeOverflow [Minimum date (01/05/2024) must come before Maximum date (01/01/2024).]
        <input type=number min=1e30 value=5> => rangeUnderflow [Value must be greater than or equal to 1e+30.]
        <input type=number min=1.50 value=1> => rangeUnderflow,stepMismatch [Value must be greater than or equal to 1.5.]
        <input type=date value=2024-01-05 step=2> =>  []
        <input type=number value=5 step=2> =>  []
        <input type=number min=5 max=5 value=7> => rangeOverflow [Value must be 5.]
        <input type=email value="ä@b.c"> => typeMismatch [A part followed by '@' should not contain the symbol 'ä'.]
        <input type=email value="a@ä.c"> =>  []
        <input type=email value="a@b."> => typeMismatch ['.' is used at a wrong position in 'b.'.]
        <input type=email value="a@.b"> => typeMismatch ['.' is used at a wrong position in '.b'.]
        <input type=email value="a@b_c"> => typeMismatch [A part following '@' should not contain the symbol '_'.]
        <input type=email value="a..b@c"> =>  []
        <input type=email value="a(b@c"> => typeMismatch [A part followed by '@' should not contain the symbol '('.]
        <input type=email value="a@b c"> => typeMismatch [A part following '@' should not contain the symbol ' '.]
        <input type=email multiple value=","> => typeMismatch [Please enter a non-empty email address.]
        <input type=email multiple value="a@b,c"> => typeMismatch [Please include an '@' in the email address. 'c' is missing an '@'.]
        <input type=url value="http://"> => typeMismatch [Please enter a URL.]
        <input type=url value="//a"> => typeMismatch [Please enter a URL.]
        <input type=url value="1a:b"> => typeMismatch [Please enter a URL.]
        <input type=url value="http://[x"> => typeMismatch [Please enter a URL.]
        <input type=url value="http://a:b"> => typeMismatch [Please enter a URL.]
        <input type=url value="foo bar:x"> => typeMismatch [Please enter a URL.]
        """;
}
