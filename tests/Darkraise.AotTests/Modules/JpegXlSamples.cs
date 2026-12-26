namespace Darkraise.AotTests.Modules;

// Six cases of the jpeg-xl conformance corpus, byte for byte (JxlIdentifyTests compares them), as the checks read no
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

    // cases/synth-lf-frame-1/input.jxl: a 256x192 XYB VarDCT image taking its DC from an LF frame, with Gaborish and EPF
    public static byte[] LfFrame { get; } =
        Convert.FromBase64String(
            """
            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
            """
        );
}
