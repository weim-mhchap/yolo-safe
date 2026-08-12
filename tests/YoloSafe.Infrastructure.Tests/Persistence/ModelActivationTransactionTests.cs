using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Persistence;
using Xunit;

namespace YoloSafe.Infrastructure.Tests.Persistence;

public sealed class ModelActivationTransactionTests
{
    [Fact]
    public async Task RollbackModelAsync_UsesMonotonicHistoryWhenAllCallerTimestampsAreEqual()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        var first = Model("1");
        var second = Model("2");
        var third = Model("3");
        await repository.SaveModelAsync(first);
        await repository.SaveModelAsync(second);
        await repository.SaveModelAsync(third);
        var time = DateTimeOffset.UnixEpoch;
        await repository.ActivateModelAsync(first.PackageId, "operator", time);
        await repository.ActivateModelAsync(second.PackageId, "operator", time);
        await repository.ActivateModelAsync(third.PackageId, "operator", time);

        var rolledBack = await repository.RollbackModelAsync("PersonPhoneDetector", third.PackageId, (_, _) => Task.CompletedTask, "operator", time);

        Assert.Equal(second.PackageId, rolledBack!.PackageId);
    }

    [Fact]
    public async Task RollbackModelAsync_ConditionallyRejectsAChangedCurrentPackage()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        var first = Model("1");
        var second = Model("2");
        await repository.SaveModelAsync(first);
        await repository.SaveModelAsync(second);
        await repository.ActivateModelAsync(first.PackageId, "operator", DateTimeOffset.UnixEpoch);
        await repository.ActivateModelAsync(second.PackageId, "other-operator", DateTimeOffset.UnixEpoch);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.RollbackModelAsync("PersonPhoneDetector", first.PackageId, (_, _) => Task.CompletedTask, "operator", DateTimeOffset.UnixEpoch));

        Assert.Equal(second.PackageId, (await repository.GetActiveModelAsync("PersonPhoneDetector"))!.PackageId);
    }

    [Fact]
    public async Task RollbackAndConcurrentActivation_AreSerializedWithoutOverwritingTheLaterActivation()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        var first = Model("1");
        var second = Model("2");
        var third = Model("3");
        await repository.SaveModelAsync(first);
        await repository.SaveModelAsync(second);
        await repository.SaveModelAsync(third);
        await repository.ActivateModelAsync(first.PackageId, "operator", DateTimeOffset.UnixEpoch);
        await repository.ActivateModelAsync(second.PackageId, "operator", DateTimeOffset.UnixEpoch);
        var validatorEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRollback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var rollback = repository.RollbackModelAsync("PersonPhoneDetector", second.PackageId, async (_, _) =>
        {
            validatorEntered.SetResult();
            await allowRollback.Task;
        }, "rollback-operator", DateTimeOffset.UnixEpoch);
        await validatorEntered.Task;
        var activationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activation = Task.Run(async () =>
        {
            activationStarted.SetResult();
            return await repository.ActivateModelAsync(third.PackageId, "activation-operator", DateTimeOffset.UnixEpoch);
        });
        await activationStarted.Task;
        allowRollback.SetResult();
        await Task.WhenAll((Task)rollback, activation);

        Assert.Equal(third.PackageId, (await repository.GetActiveModelAsync("PersonPhoneDetector"))!.PackageId);
    }

    private static ModelPackageConfiguration Model(string version) => new(
        Guid.NewGuid(), "PersonPhoneDetector", "Model", version, "Models/model.onnx", "[\"person\",\"cell phone\"]",
        new string('A', 64), "Apache-2.0", "reviewed", false, DateTimeOffset.UnixEpoch)
    {
        ManifestJson = "{}",
        ImportState = "Ready"
    };
}
