using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class ModelPartsTests
{
    [Fact]
    public void Only_KeepsThePartWhereItStands()
    {
        Model model = new MadeFigure().Box("body", -20, 20, -10, 10, 60, 200).Box("head", -10, 10, -10, 10, 20, 60).Build();

        Model head = ModelParts.Only(model, "head");

        Assert.Equal([("body", 12), ("head", 12)], ModelParts.Of(model).Select(part => (part.Name, part.Triangles)));
        Assert.Equal("head", Assert.Single(ModelParts.Of(head)).Name);
        Assert.Equal((1.4f, 1.8f), (ModelFacts.Of(head).Bounds.Min.Y, ModelFacts.Of(head).Bounds.Max.Y));
        Assert.Empty(ModelParts.Of(ModelParts.Only(model, "hand")));
    }
}
