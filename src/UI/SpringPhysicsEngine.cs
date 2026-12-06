using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace Taskpa.UI;

public sealed class SpringPhysicsEngine : IDisposable
{
    private sealed class SpringChannel
    {
        public double Current;
        public double Velocity;
        public double Target;
        public double Omega;
        public double DampingRatio;
        public double Epsilon;
        public Action<double> Apply;

        public SpringChannel(double initial, double omega, double dampingRatio, double epsilon, Action<double> apply)
        {
            Current = initial;
            Velocity = 0.0;
            Target = initial;
            Omega = omega;
            DampingRatio = dampingRatio;
            Epsilon = epsilon;
            Apply = apply;
        }
    }

    private readonly Dictionary<string, SpringChannel> _channels = new();
    private readonly Stopwatch _clock = new();
    private long _lastTicks;
    private bool _running;
    private bool _disposed;

    public bool IsRunning => _running;

    public void Register(string key, double initialValue, double stiffness, double epsilon, Action<double> apply, double dampingRatio = 0.96)
    {

        _channels[key] = new SpringChannel(initialValue, Math.Clamp(stiffness, 6.0, 40.0), dampingRatio, epsilon, apply);
        apply(initialValue);
    }

    public void Unregister(string key) => _channels.Remove(key);

    public void SetTarget(string key, double target, double? stiffnessOverride = null)
    {
        if (!_channels.TryGetValue(key, out var ch)) return;
        ch.Target = target;
        if (stiffnessOverride.HasValue) ch.Omega = Math.Clamp(stiffnessOverride.Value, 6.0, 40.0);

        if (Math.Abs(ch.Target - ch.Current) > ch.Epsilon || Math.Abs(ch.Velocity) > ch.Epsilon)
        {
            EnsureRunning();
        }
    }

    public void Snap(string key, double value)
    {
        if (!_channels.TryGetValue(key, out var ch)) return;
        ch.Current = value;
        ch.Target = value;
        ch.Velocity = 0.0;
        ch.Apply(value);
    }

    public double GetCurrent(string key) => _channels.TryGetValue(key, out var ch) ? ch.Current : 0.0;

    public static void StepCriticallyDampedSpring(
        ref double current,
        ref double velocity,
        double target,
        double omega,
        double dampingRatio,
        double dtSeconds)
    {
        double dt = Math.Clamp(dtSeconds, 0.0005, 0.04);

        int steps = dt > 0.008 ? (int)Math.Ceiling(dt / 0.008) : 1;
        double subDt = dt / steps;

        for (int i = 0; i < steps; i++)
        {
            double disp = current - target;
            double accel = -omega * omega * disp - 2.0 * dampingRatio * omega * velocity;
            velocity += accel * subDt;
            current += velocity * subDt;
        }
    }

    public static double StepExponential(double current, double target, double stiffness, double dtSeconds)
    {
        double clampedDt = Math.Clamp(dtSeconds, 0.0005, 0.05);
        double alpha = 1.0 - Math.Exp(-stiffness * clampedDt);
        return current + (target - current) * alpha;
    }

    public static (double Scale, double LiftY) ComputeParabolicMagnification(
        double distancePx, double influenceRadiusPx, double peakExtraScale, double maxLiftY)
    {
        if (influenceRadiusPx <= 0 || distancePx >= influenceRadiusPx)
            return (1.0, 0.0);

        double factor = Math.Cos(Math.PI * Math.Max(0.0, distancePx) / (2.0 * influenceRadiusPx));
        factor *= factor;
        return (1.0 + peakExtraScale * factor, maxLiftY * factor);
    }

    private void EnsureRunning()
    {
        if (_running || _disposed) return;
        _running = true;
        _clock.Restart();
        _lastTicks = _clock.ElapsedTicks;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRunning()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnRendering;
        _clock.Stop();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            StopRunning();
            return;
        }

        long nowTicks = _clock.ElapsedTicks;
        double dt = (double)(nowTicks - _lastTicks) / Stopwatch.Frequency;
        _lastTicks = nowTicks;
        if (dt <= 0.0001) dt = 1.0 / 120.0;

        bool anyActive = false;
        foreach (var ch in _channels.Values)
        {
            double diff = Math.Abs(ch.Target - ch.Current);
            double speed = Math.Abs(ch.Velocity);

            if (diff <= ch.Epsilon && speed <= ch.Epsilon * 2.0)
            {
                if (ch.Current != ch.Target || ch.Velocity != 0.0)
                {
                    ch.Current = ch.Target;
                    ch.Velocity = 0.0;
                    ch.Apply(ch.Current);
                }
                continue;
            }

            StepCriticallyDampedSpring(ref ch.Current, ref ch.Velocity, ch.Target, ch.Omega, ch.DampingRatio, dt);

            if (Math.Abs(ch.Target - ch.Current) <= ch.Epsilon && Math.Abs(ch.Velocity) <= ch.Epsilon * 2.0)
            {
                ch.Current = ch.Target;
                ch.Velocity = 0.0;
            }
            else
            {
                anyActive = true;
            }
            ch.Apply(ch.Current);
        }

        if (!anyActive)
        {
            StopRunning();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRunning();
        _channels.Clear();
    }
}
