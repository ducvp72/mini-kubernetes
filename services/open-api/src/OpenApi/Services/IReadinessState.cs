namespace MiniK8s.OpenApi.Services;

public interface IReadinessState
{
    bool IsReady { get; }

    void MarkNotReady();
}
