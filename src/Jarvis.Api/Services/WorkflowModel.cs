using Jarvis.Providers;

namespace Jarvis.Api.Services;

/// <summary>
/// The model behind Build mode. With live keys it has NO offline fallback: a busy model must show up as an error, so the engine can wait
/// and try again instead of treating an offline "I am busy" sentence as a plan or a finished step. Without keys it is the normal provider.
/// </summary>
public sealed record WorkflowModel(ILlmProvider Provider);
