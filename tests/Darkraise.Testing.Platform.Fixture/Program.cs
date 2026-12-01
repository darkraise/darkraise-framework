using Darkraise.Testing.Platform;

return await DarkraisePlatform.RunAsync(
    args,
    DarkraiseTestRegistry.Build(),
    Darkraise.Testing.PlatformFixture.SelfRegisteredExtensions.AddSelfRegisteredExtensions
);
