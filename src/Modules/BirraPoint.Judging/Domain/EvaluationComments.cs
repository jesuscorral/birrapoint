namespace BirraPoint.Judging.Domain;

/// <summary>The five per-section comments of a tasting sheet (FR-025); the minimum length is enforced by <see cref="Evaluation"/>.</summary>
internal sealed record EvaluationComments(string Aroma, string Appearance, string Flavor, string Mouthfeel, string Overall);
