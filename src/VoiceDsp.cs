using System;

namespace ParrotVoice
{
    public static class VoiceDsp
    {
        public static float[] Process(float[] monoInput, int sampleRate, VoiceEffectParams p)
        {
            if (monoInput == null || monoInput.Length == 0) return new float[0];
            if (p == null) return CloneArray(monoInput);

            bool isIdentity =
                p.Preset == VoicePreset.Original ||
                (Math.Abs(p.PitchSemitones) < 0.05 &&
                 Math.Abs(p.SpeedRatio - 1.0) < 0.01 &&
                 p.ReverbMix < 0.01 &&
                 !p.EnableRobot &&
                 !p.EnableParrotTone &&
                 Math.Abs(p.WarmthDb) < 0.1 &&
                 Math.Abs(p.BrightnessDb) < 0.1);

            if (isIdentity)
            {
                float[] copy = CloneArray(monoInput);
                NormalizeAndLimit(copy, 0.90f);
                return copy;
            }

            float[] buf = CloneArray(monoInput);

            double pitchFactor = Math.Pow(2.0, Clamp(p.PitchSemitones, -12.0, 12.0) / 12.0);
            double speedFactor = Clamp(p.SpeedRatio, 0.55, 1.85);

            // Pitch shift = resample by pitchFactor (changes pitch AND duration by 1/pitchFactor),
            // then WSOLA time-scale so final duration equals originalLength / speedFactor.
            // Required time-stretch factor (outputLen / inputLen) = pitchFactor / speedFactor.
            double wsolaRatio = pitchFactor / speedFactor;

            if (Math.Abs(wsolaRatio - 1.0) > 0.015)
            {
                buf = WsolaTimeStretch(buf, sampleRate, wsolaRatio);
            }

            if (Math.Abs(pitchFactor - 1.0) > 0.01)
            {
                buf = ResampleCubic(buf, pitchFactor);
            }

            // Tone shaping via Biquad filters
            if (Math.Abs(p.WarmthDb) >= 0.2)
            {
                ApplyBiquad(buf, Biquad.LowShelf(sampleRate, 240.0, p.WarmthDb));
            }
            if (Math.Abs(p.BrightnessDb) >= 0.2)
            {
                ApplyBiquad(buf, Biquad.HighShelf(sampleRate, 2400.0, p.BrightnessDb));
            }

            // Parrot squawk presence + subtle chirp vibrato
            if (p.EnableParrotTone)
            {
                ApplyBiquad(buf, Biquad.PeakingEq(sampleRate, 1850.0, 1.3, 4.5));
                ApplyBiquad(buf, Biquad.HighPass(sampleRate, 170.0, 0.707));
                ApplySubtleTremolo(buf, sampleRate, 19.0, 0.14);
            }

            // Robot / electronic voice: ring modulation + short metallic comb filter
            if (p.EnableRobot)
            {
                ApplyRobotEffect(buf, sampleRate);
            }

            // Schroeder reverb / echo
            if (p.ReverbMix > 0.01)
            {
                buf = ApplyReverb(buf, sampleRate, Clamp(p.ReverbMix, 0.0, 0.85));
            }

            ApplyEdgeFades(buf, sampleRate, 0.015);
            NormalizeAndLimit(buf, 0.92f);
            return buf;
        }

        public static float[] TrimSilence(float[] mono, int sampleRate, float thresholdRms, double padSec)
        {
            if (mono == null || mono.Length == 0) return new float[0];
            int win = Math.Max(1, sampleRate / 100); // 10ms
            int first = -1;
            int last = -1;

            for (int i = 0; i < mono.Length; i += win)
            {
                int end = Math.Min(mono.Length, i + win);
                double sum = 0.0;
                for (int j = i; j < end; j++)
                {
                    double v = mono[j];
                    sum += v * v;
                }
                double rms = Math.Sqrt(sum / Math.Max(1, end - i));
                if (rms >= thresholdRms)
                {
                    if (first < 0) first = i;
                    last = end;
                }
            }

            if (first < 0 || last <= first) return new float[0];

            int pad = (int)(sampleRate * padSec);
            int s = Math.Max(0, first - pad);
            int e = Math.Min(mono.Length, last + pad);
            int len = e - s;
            float[] res = new float[len];
            Array.Copy(mono, s, res, 0, len);
            ApplyEdgeFades(res, sampleRate, 0.02);
            return res;
        }

        private static float[] CloneArray(float[] src)
        {
            float[] dst = new float[src.Length];
            Array.Copy(src, dst, src.Length);
            return dst;
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        private static float[] ResampleCubic(float[] input, double rate)
        {
            int outLen = Math.Max(1, (int)Math.Round(input.Length / rate));
            float[] output = new float[outLen];
            int n = input.Length;

            for (int i = 0; i < outLen; i++)
            {
                double pos = i * rate;
                int idx = (int)Math.Floor(pos);
                double t = pos - idx;

                float y0 = input[ClampIndex(idx - 1, n)];
                float y1 = input[ClampIndex(idx, n)];
                float y2 = input[ClampIndex(idx + 1, n)];
                float y3 = input[ClampIndex(idx + 2, n)];

                // Catmull-Rom cubic interpolation
                double a0 = -0.5 * y0 + 1.5 * y1 - 1.5 * y2 + 0.5 * y3;
                double a1 = y0 - 2.5 * y1 + 2.0 * y2 - 0.5 * y3;
                double a2 = -0.5 * y0 + 0.5 * y2;
                double a3 = y1;

                output[i] = (float)(((a0 * t + a1) * t + a2) * t + a3);
            }
            return output;
        }

        private static int ClampIndex(int i, int len)
        {
            if (i < 0) return 0;
            if (i >= len) return len - 1;
            return i;
        }

        // WSOLA (Waveform Similarity Overlap-Add) preserves speech naturalness during time stretching
        private static float[] WsolaTimeStretch(float[] input, int sampleRate, double ratio)
        {
            int inLen = input.Length;
            int outLen = Math.Max(1, (int)Math.Round(inLen * ratio));
            if (inLen < sampleRate / 10) return CloneArray(input);

            int winSize = (int)(sampleRate * 0.036); // 36ms window
            if ((winSize & 1) == 1) winSize++;
            int halfWin = winSize / 2;
            int synthHop = halfWin;
            int searchRadius = (int)(sampleRate * 0.012); // +/- 12ms correlation search

            float[] hann = new float[winSize];
            for (int i = 0; i < winSize; i++)
            {
                hann[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / winSize)));
            }

            float[] output = new float[outLen + winSize];
            float[] norm = new float[outLen + winSize];

            // Copy initial frame
            for (int i = 0; i < winSize && i < inLen; i++)
            {
                output[i] += input[i] * hann[i];
                norm[i] += hann[i];
            }

            int prevInPos = 0;
            int outPos = synthHop;

            while (outPos < outLen)
            {
                int idealInPos = (int)Math.Round(outPos / ratio);
                if (idealInPos >= inLen - winSize) break;

                int natPos = prevInPos + synthHop;
                int bestPos = idealInPos;

                if (natPos + halfWin < inLen)
                {
                    int sMin = Math.Max(0, idealInPos - searchRadius);
                    int sMax = Math.Min(inLen - winSize, idealInPos + searchRadius);
                    double bestScore = -1e30;

                    // Stride by 2 samples for fast, accurate correlation
                    for (int cand = sMin; cand <= sMax; cand += 2)
                    {
                        double dot = 0.0;
                        double e1 = 0.0;
                        double e2 = 0.0;
                        for (int k = 0; k < halfWin; k += 2)
                        {
                            double a = input[natPos + k];
                            double b = input[cand + k];
                            dot += a * b;
                            e1 += a * a;
                            e2 += b * b;
                        }
                        double denom = Math.Sqrt(e1 * e2) + 1e-9;
                        double score = dot / denom;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestPos = cand;
                        }
                    }
                }

                for (int i = 0; i < winSize; i++)
                {
                    float w = hann[i];
                    output[outPos + i] += input[bestPos + i] * w;
                    norm[outPos + i] += w;
                }

                prevInPos = bestPos;
                outPos += synthHop;
            }

            float[] trimmed = new float[outLen];
            for (int i = 0; i < outLen; i++)
            {
                trimmed[i] = norm[i] > 1e-4f ? (output[i] / norm[i]) : output[i];
            }
            return trimmed;
        }

        private static void ApplySubtleTremolo(float[] buf, int sampleRate, double rateHz, double depth)
        {
            double w = 2.0 * Math.PI * rateHz / sampleRate;
            for (int i = 0; i < buf.Length; i++)
            {
                double mod = (1.0 - depth * 0.5) + (depth * 0.5) * Math.Sin(w * i);
                buf[i] = (float)(buf[i] * mod);
            }
        }

        private static void ApplyRobotEffect(float[] buf, int sampleRate)
        {
            // Bandpass for vocal clarity + metallic comb + ring modulator
            ApplyBiquad(buf, Biquad.HighPass(sampleRate, 220.0, 0.707));
            ApplyBiquad(buf, Biquad.LowPass(sampleRate, 3600.0, 0.707));

            int delaySamples = Math.Max(16, (int)(sampleRate / 115.0)); // ~115Hz metallic resonance
            float[] comb = new float[buf.Length];
            double w = 2.0 * Math.PI * 62.0 / sampleRate;

            for (int i = 0; i < buf.Length; i++)
            {
                float x = buf[i];
                float fb = (i >= delaySamples) ? comb[i - delaySamples] * 0.58f : 0f;
                float c = x + fb;
                comb[i] = c;

                double ring = Math.Sin(w * i);
                buf[i] = (float)(c * 0.55 + (x * ring) * 0.55);
            }
        }

        private static float[] ApplyReverb(float[] input, int sampleRate, double mix)
        {
            int tailSamples = (int)(sampleRate * 0.75);
            float[] dry = new float[input.Length + tailSamples];
            Array.Copy(input, dry, input.Length);

            int[] combDelays = new int[]
            {
                (int)(sampleRate * 0.0297),
                (int)(sampleRate * 0.0371),
                (int)(sampleRate * 0.0411),
                (int)(sampleRate * 0.0437)
            };
            float[] combGains = new float[] { 0.78f, 0.75f, 0.72f, 0.69f };

            float[] wet = new float[dry.Length];
            for (int c = 0; c < combDelays.Length; c++)
            {
                int d = Math.Max(1, combDelays[c]);
                float g = combGains[c];
                float[] line = new float[dry.Length];
                float lp = 0f;
                for (int i = 0; i < dry.Length; i++)
                {
                    float prev = (i >= d) ? line[i - d] : 0f;
                    lp = lp * 0.35f + prev * 0.65f; // warm damping
                    line[i] = dry[i] + lp * g;
                    wet[i] += line[i] * 0.25f;
                }
            }

            // Two short all-pass diffusers
            wet = AllPass(wet, Math.Max(1, (int)(sampleRate * 0.005)), 0.65f);
            wet = AllPass(wet, Math.Max(1, (int)(sampleRate * 0.0017)), 0.65f);

            float[] outBuf = new float[dry.Length];
            float dryGain = (float)(1.0 - mix * 0.45);
            float wetGain = (float)mix;
            for (int i = 0; i < dry.Length; i++)
            {
                outBuf[i] = dry[i] * dryGain + wet[i] * wetGain;
            }
            return outBuf;
        }

        private static float[] AllPass(float[] input, int delay, float g)
        {
            float[] output = new float[input.Length];
            for (int i = 0; i < input.Length; i++)
            {
                float x = input[i];
                float xd = (i >= delay) ? input[i - delay] : 0f;
                float yd = (i >= delay) ? output[i - delay] : 0f;
                output[i] = -g * x + xd + g * yd;
            }
            return output;
        }

        private static void ApplyEdgeFades(float[] buf, int sampleRate, double fadeSec)
        {
            int fade = Math.Min(buf.Length / 4, Math.Max(1, (int)(sampleRate * fadeSec)));
            for (int i = 0; i < fade; i++)
            {
                float g = (float)i / fade;
                buf[i] *= g;
                buf[buf.Length - 1 - i] *= g;
            }
        }

        public static void NormalizeAndLimit(float[] buf, float targetPeak)
        {
            float peak = 0f;
            for (int i = 0; i < buf.Length; i++)
            {
                float a = Math.Abs(buf[i]);
                if (a > peak) peak = a;
            }
            if (peak < 1e-5f) return;

            float gain = Math.Min(6.0f, targetPeak / peak);
            for (int i = 0; i < buf.Length; i++)
            {
                float v = buf[i] * gain;
                // Gentle soft clipping via tanh
                if (Math.Abs(v) > 0.85f)
                {
                    v = (float)Math.Tanh(v);
                }
                buf[i] = v;
            }
        }

        private struct Biquad
        {
            public double b0, b1, b2, a1, a2;

            public static Biquad LowPass(double fs, double f0, double q)
            {
                double w0 = 2.0 * Math.PI * f0 / fs;
                double cosw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                double a0 = 1.0 + alpha;
                return new Biquad
                {
                    b0 = ((1.0 - cosw) * 0.5) / a0,
                    b1 = (1.0 - cosw) / a0,
                    b2 = ((1.0 - cosw) * 0.5) / a0,
                    a1 = (-2.0 * cosw) / a0,
                    a2 = (1.0 - alpha) / a0
                };
            }

            public static Biquad HighPass(double fs, double f0, double q)
            {
                double w0 = 2.0 * Math.PI * f0 / fs;
                double cosw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                double a0 = 1.0 + alpha;
                return new Biquad
                {
                    b0 = ((1.0 + cosw) * 0.5) / a0,
                    b1 = (-(1.0 + cosw)) / a0,
                    b2 = ((1.0 + cosw) * 0.5) / a0,
                    a1 = (-2.0 * cosw) / a0,
                    a2 = (1.0 - alpha) / a0
                };
            }

            public static Biquad PeakingEq(double fs, double f0, double q, double gainDb)
            {
                double A = Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * f0 / fs;
                double cosw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                double a0 = 1.0 + alpha / A;
                return new Biquad
                {
                    b0 = (1.0 + alpha * A) / a0,
                    b1 = (-2.0 * cosw) / a0,
                    b2 = (1.0 - alpha * A) / a0,
                    a1 = (-2.0 * cosw) / a0,
                    a2 = (1.0 - alpha / A) / a0
                };
            }

            public static Biquad LowShelf(double fs, double f0, double gainDb)
            {
                double A = Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * f0 / fs;
                double cosw = Math.Cos(w0);
                double sinw = Math.Sin(w0);
                double alpha = sinw / 2.0 * Math.Sqrt(2.0);
                double sqA = Math.Sqrt(A);
                double a0 = (A + 1.0) + (A - 1.0) * cosw + 2.0 * sqA * alpha;
                return new Biquad
                {
                    b0 = (A * ((A + 1.0) - (A - 1.0) * cosw + 2.0 * sqA * alpha)) / a0,
                    b1 = (2.0 * A * ((A - 1.0) - (A + 1.0) * cosw)) / a0,
                    b2 = (A * ((A + 1.0) - (A - 1.0) * cosw - 2.0 * sqA * alpha)) / a0,
                    a1 = (-2.0 * ((A - 1.0) + (A + 1.0) * cosw)) / a0,
                    a2 = ((A + 1.0) + (A - 1.0) * cosw - 2.0 * sqA * alpha) / a0
                };
            }

            public static Biquad HighShelf(double fs, double f0, double gainDb)
            {
                double A = Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * f0 / fs;
                double cosw = Math.Cos(w0);
                double sinw = Math.Sin(w0);
                double alpha = sinw / 2.0 * Math.Sqrt(2.0);
                double sqA = Math.Sqrt(A);
                double a0 = (A + 1.0) - (A - 1.0) * cosw + 2.0 * sqA * alpha;
                return new Biquad
                {
                    b0 = (A * ((A + 1.0) + (A - 1.0) * cosw + 2.0 * sqA * alpha)) / a0,
                    b1 = (-2.0 * A * ((A - 1.0) + (A + 1.0) * cosw)) / a0,
                    b2 = (A * ((A + 1.0) + (A - 1.0) * cosw - 2.0 * sqA * alpha)) / a0,
                    a1 = (2.0 * ((A - 1.0) - (A + 1.0) * cosw)) / a0,
                    a2 = ((A + 1.0) - (A - 1.0) * cosw - 2.0 * sqA * alpha) / a0
                };
            }
        }

        private static void ApplyBiquad(float[] buf, Biquad q)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < buf.Length; i++)
            {
                double x0 = buf[i];
                double y0 = q.b0 * x0 + q.b1 * x1 + q.b2 * x2 - q.a1 * y1 - q.a2 * y2;
                x2 = x1; x1 = x0;
                y2 = y1; y1 = y0;
                buf[i] = (float)y0;
            }
        }
    }
}
