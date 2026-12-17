namespace Darkraise.AotTests.Modules;

// Four cases of the jpeg-xl conformance corpus, byte for byte (JxlIdentifyTests compares them), as the checks read no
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

    // cases/synth-mc-gray8/input.jxl: a 64x48 8-bit gray modular image coded without transforms
    public static byte[] Modular { get; } =
        Convert.FromBase64String(
            """
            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
            """
        );
}
