// Test types in convention-matching namespaces — must use block-scoped namespaces
// so ViewLocator convention (.ViewModels → .Views) is exercised correctly.

namespace Darkraise.Tests.Win32UI.ViewModels
{
    using Darkraise.Mvvm;

    public class SampleViewModel : DarkraiseScreen { }

    public class AnotherViewModel : DarkraiseScreen { }
}

namespace Darkraise.Tests.Win32UI.Views
{
    using Darkraise.Tests.Win32UI.ViewModels;
    using Darkraise.Win32UI.Controls;
    using Darkraise.Win32UI.Mvvm;

    public class SampleView : ViewBase<SampleViewModel>
    {
        protected override Control BuildView(SampleViewModel vm) => new Panel();
    }

    public class AnotherView : ViewBase<AnotherViewModel>
    {
        protected override Control BuildView(AnotherViewModel vm) => new Panel();
    }
}

// ── Tests ─────────────────────────────────────────────────────────────────────

namespace Darkraise.Tests.Win32UI
{
    using Darkraise.Mvvm;
    using Darkraise.Win32UI.Controls;
    using Darkraise.Win32UI.Mvvm;
    using Darkraise.Win32UI.Theming;

    public class UnknownViewModel : DarkraiseScreen { }

    [Collection("ThemeManager")]
    public class ViewLocatorTests
    {
        public ViewLocatorTests()
        {
            ThemeManager.Initialize();
            ViewLocator.SetAssemblies(typeof(ViewLocatorTests).Assembly);
        }

        [Fact]
        public void ResolveViewType_ByConvention()
        {
            var viewType = ViewLocator.ResolveViewType(typeof(ViewModels.SampleViewModel));
            Assert.Equal(typeof(Views.SampleView), viewType);
        }

        [Fact]
        public void ResolveViewType_ExplicitOverride()
        {
            ViewLocator.Register<ViewModels.SampleViewModel, Views.SampleView>();
            var viewType = ViewLocator.ResolveViewType(typeof(ViewModels.SampleViewModel));
            Assert.Equal(typeof(Views.SampleView), viewType);
        }

        [Fact]
        public void ResolveViewType_UnknownViewModel_ReturnsNull()
        {
            var viewType = ViewLocator.ResolveViewType(typeof(UnknownViewModel));
            Assert.Null(viewType);
        }

        [Fact]
        public void CreateView_ReturnsRootControl()
        {
            var vm = new ViewModels.SampleViewModel();
            var root = ViewLocator.CreateView(vm);
            Assert.NotNull(root);
            Assert.IsType<Panel>(root);
        }
    }

    [Collection("ThemeManager")]
    public class DataTemplateBinderTests
    {
        public DataTemplateBinderTests()
        {
            ThemeManager.Initialize();
            DataTemplateBinder.ScanAndRegister(typeof(DataTemplateBinderTests).Assembly);
        }

        [Fact]
        public void ScanAndRegister_FindsViewBaseSubtypes()
        {
            var viewType = DataTemplateBinder.GetViewType(typeof(ViewModels.SampleViewModel));
            Assert.Equal(typeof(Views.SampleView), viewType);
        }

        [Fact]
        public void Register_ExplicitBinding_TakesEffect()
        {
            DataTemplateBinder.Register<ViewModels.AnotherViewModel, Views.AnotherView>();
            var viewType = DataTemplateBinder.GetViewType(typeof(ViewModels.AnotherViewModel));
            Assert.Equal(typeof(Views.AnotherView), viewType);
        }

        [Fact]
        public void CreateViewForModel_ReturnsRootControl()
        {
            var vm = new ViewModels.SampleViewModel();
            var root = DataTemplateBinder.CreateViewForModel(vm);
            Assert.NotNull(root);
            Assert.IsType<Panel>(root);
        }

        [Fact]
        public void CreateViewForModel_UnknownViewModel_ThrowsDescriptiveError()
        {
            ViewLocator.SetAssemblies(typeof(DataTemplateBinderTests).Assembly);
            var vm = new UnknownViewModel();

            var ex = Assert.Throws<InvalidOperationException>(() => DataTemplateBinder.CreateViewForModel(vm));

            // The message must tell the consumer what was looked for and how to fix it —
            // a missing View previously produced a silently blank window.
            Assert.Contains(nameof(UnknownViewModel), ex.Message);
            Assert.Contains("UnknownView", ex.Message);
            Assert.Contains("Register", ex.Message);
        }
    }
}
