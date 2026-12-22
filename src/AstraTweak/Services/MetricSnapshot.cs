namespace AstraTweak.Services;

public readonly record struct MetricSnapshot(double Cpu, double Ram, double Disk, double NetKB, double Gpu = 0)
{
    public static MetricSnapshot Empty { get; } = new(0, 0, 0, 0);
}
