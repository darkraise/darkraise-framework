namespace Darkraise.AotTests.Modules;

// Five cases of the jpeg-xl conformance corpus, byte for byte (JxlIdentifyTests compares them), as the checks read no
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

    // cases/synth-vardct-d4/input.jxl: a 256x192 XYB VarDCT image at distance 4 without restoration filters
    public static byte[] VarDct { get; } =
        Convert.FromBase64String(
            """
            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
            dPG4vkIA
            """
        );
}
