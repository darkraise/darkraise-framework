namespace Darkraise.AotTests.Modules;

// Three cases of the jpeg-xl conformance corpus, byte for byte (JxlIdentifyTests compares them), as the checks read no
// repository file.
internal static class JpegXlSamples
{
    // cases/synth-crop-empty-canvas/input.jxl: a 48x40 bare codestream of three 100 ms frames with alpha, two of them cropped
    public static byte[] Animation { get; } =
        Convert.FromBase64String(
            """
            /wqJBANYEwgQIBkAAOgBSygx3Yz1wWfwulAYlIKChIKSB4goAIFAN3QEBzEGIxADqH9jjBt/dyMAMEAIUACQGDiFAoCEjNEhAl7+/9P//yd+4L4N
            gJMBQwZMqVmA3mrW3EeAagguYotSa2D9tOBiBR5/xsQD71DYKglsJGWCpB7Iw8RYSOhv4woIkEDAAAYQRJIBAOQASygl1iEVFEyIgHMYxhjDGCwk
            1JkxY8aYeQGBAALJsrwhD+OPH+v/z/n/RSMyrULY2apxaBaBMMoACJCgwAIFDESSBQDcAEs4aBjC2xkKCiYoUIXSjoqRxwsIBRAw6gQwII0YgNP+
            BDMMecPUz2A1////////q/+JDw168CE=
            """
        );

    // cases/jbrd-progressive/input.jxl: a 32x32 image in a container, its codestream split over two jxlp boxes, with a jbrd box
    public static byte[] Container { get; } =
        Convert.FromBase64String(
            """
            AAAADEpYTCANCocKAAAAFGZ0eXBqeGwgAAAAAGp4bCAAAAARanhscAAAAAD/CkdAJAAAANxqYnJkwG0TCEIjNEIjNEIjNI3QCI3QMiAAQo0SEIRQ
            AAAA3BiUwv8KwggAAADkqOz/k0gCAAAAYbZs/7+QUgAAAARRDx116OH/L8QLAgAAAOJy9YeOGvTQwQ+X/0/CJAAAABjmmGUG/eP/pEoAAABAw/3+
            x/8LJgEAAAA0+NC//7+UAAAAgGDw/5MqAQAAAA3z+x//CwABQCRBUAgAEPwBBgR/QAHGLwBA8IcACAAQQCBA8EMYEPwQBQQ/BAAAAAAAAAALCIDg
            ABBKRklGAAEBAAABAAEAAAMAAAFfanhscIAAAAHgWwIQADAFDGQMZAxk/v8OAAAYAAgAAQAAAAAAgIAliUSIu7keAlAma3FvoFAoJSkoKFyCQ9XI
            SDIS99BhHRERFRsdoxnXRwEAGhPwAO34kJXrJumSiHv2XYFzI8XZFQRe5Ez3B3RO1MAJIKZ01Sqg5McavRJ+VxGlQjTmi6Z492ya3iIuwsEXaGDS
            oR0UGop9CcN0rwNcdwPwFgAAAAAAQCEFVliVKYo8MUZFRioejzEyY2SMDAOmBzhwkdOJVFsOqudMVIoH9fOv1lBfz1wMiNsAipcYjwZmdvgvBx3F
            NLSfw6OF+ZiMYUA4WIgCLJwORB+txE6M4q1rPmSorSdpcGdd7EI4iCK5rcFDHx4M9bi4kBZ0I80662y7In5cOKc6kAkARoN+43CZ6g4Mzc9yco/h
            x4kp9AJ1PyHFSx0gOXI7W7SqIf8h1T6GLxCyAErg1QI=
            """
        );

    // cases/synth-mod-palette/input.jxl: a 64x48 lossless sRGB image
    public static byte[] Palette { get; } =
        Convert.FromBase64String(
            """
            /wrLQCQIBAEAnAhLKLBtvJ3tK2wUFFYK41NQUNIWhUgEbAhjDKYFYoxhNC6oaEE+Hi6wUMuxUShEUXcXiA/A9VEMwE8haWpSkxuIP6mJmszf/Yma
            1KQVpRKl0tg4lfzpK0olKlG94qvq1aTShMOUVEpUSqJNiUpJpcQjQKmkkjpmTpRu3cw21rbAlMwCCG7jMD5uxun9NlPdTYY3+RJk+//M2meVwv/l
            IkrBB5lc8wrgWnzqj4tXniQPt1ci2IXg1Jgwa32IhoYBGGnFETcuwIVGucqzwzya3Hx/o3iRjVcAXbGk7l04gbDa2zk4GlQEgc4WI/mKRpdxU/QQ
            R4Aq9Qj2C8fFXL7uiB/7AwwggRANGyMeju4/m0q8wE7brMsy+UX9PWh9eO9i2h0OUyBBBeGFoEyxlIhtPKo2GSF3ASGDY+lyEhLEZVfIL0OO4iEK
            Tgv8nPA30tY00ajmRB5UsYM53kQiS2dpZlivSKEm+bjmWQ3mWfTcMF1NH1OOc+h9G6W13o8ti0BMw4UPnHunXkY673gee+1yTXsnFBOLsQEyLqv3
            q6110bUoymWDvpIKVjwarFSoFOr1rTsdF9TwhzH7X1OFwr9bl7sEL9J2mUBrFBgBkfEkFrwQnypHamMvyOeTfG3eqsib/0LNbMxb5lMjI276cIRa
            1g9CAvPShECd0iN4EJ19O1LOzuFP4UuJx6xovNZtdJG6qISHormygmHCq3fZPolXckyVkXCyFjDoAg==
            """
        );
}
