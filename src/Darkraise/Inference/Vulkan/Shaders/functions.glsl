// The functions that are applied to single numbers.
const uint RELU = 1, SWISH = 2, GELU = 3, TANH = 4, GELU_TANH = 5, SIGMOID = 6;

vec4 apply(uint function, vec4 v) {
    switch (function) {
    case RELU:
        return max(v, 0);
    case SWISH:
        return v / (1 + exp(-v));
    case GELU:
        // Abramowitz and Stegun, 7.1.26.
        vec4 z = abs(v) * 0.70710678, t = 1 / (1 + 0.3275911 * z);
        vec4 series = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
        return max(v, 0) - 0.5 * series * exp(-z * z) * abs(v);
    case TANH:
        // The built-in one may divide infinities.
        return 1 - 2 / (1 + exp(2 * v));
    case GELU_TANH:
        // (1 + tanh(u)) / 2 is 1 / (1 + exp(-2u)), in which nothing cancels out.
        return v / (1 + exp(-v * (0.07135482 * v * v + 1.5957691)));
    case SIGMOID:
        return 1 / (1 + exp(-v));
    default:
        return v;
    }
}
