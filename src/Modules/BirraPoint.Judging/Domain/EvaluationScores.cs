namespace BirraPoint.Judging.Domain;

/// <summary>The five section scores of a tasting sheet (FR-024); the caps are enforced by <see cref="Evaluation"/>.</summary>
internal sealed record EvaluationScores(int Aroma, int Appearance, int Flavor, int Mouthfeel, int Overall);
