// Times simdjson on the uvjson benchmark inputs with the same method as ValidatorBenchmarks.cs:
// one warm-up, then 7 runs of about 256 MB each (the input repeated), best and median GB/s of input bytes.
#include "simdjson.h"

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <string>
#include <vector>

using namespace simdjson;

static const long long BytesPerRun = 256LL << 20;
static const int Repetitions = 7;
static volatile long long sink;

static std::vector<char> ReadFile(const std::string &path)
{
    std::ifstream file(path, std::ios::binary);
    return std::vector<char>((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
}

template <typename F>
static void Measure(const char *input, const char *impl, const char *variant, size_t bytes, F &&run)
{
    if (run() == false)
    {
        std::printf("| %s | %s | %s | FAILED | | |\n", input, impl, variant);
        return;
    }

    auto iterations = std::max(1LL, BytesPerRun / (long long)bytes);
    double seconds[Repetitions];

    for (int r = 0; r < Repetitions; r++)
    {
        auto start = std::chrono::steady_clock::now();
        for (long long i = 0; i < iterations; i++)
            run();
        seconds[r] = std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
    }

    std::sort(seconds, seconds + Repetitions);
    auto gigabytes = bytes * (double)iterations / 1e9;
    auto best = gigabytes / seconds[0];
    auto median = gigabytes / seconds[Repetitions / 2];
    std::printf("| %s | %s | %s | %.2f | %.2f | %.0f |\n", input, impl, variant, best, median, bytes / best);
    std::fflush(stdout);
}

int main(int argc, char **argv)
{
    if (argc < 3)
    {
        std::printf("usage: bench <input folder> <name>...\n");
        return 1;
    }

    std::printf("simdjson %s, detected best implementation: %s\n\n", SIMDJSON_VERSION,
        get_available_implementations().detect_best_supported()->name().c_str());
    std::printf("| Input | Implementation | Variant | Best GB/s | Median GB/s | Best ns/doc |\n");
    std::printf("|---|---|---|---:|---:|---:|\n");

    for (int a = 2; a < argc; a++)
    {
        auto name = argv[a];
        auto text = ReadFile(std::string(argv[1]) + "/" + name + ".json");
        auto length = text.size();

        // simdjson reads up to SIMDJSON_PADDING bytes past the end
        padded_string padded(text.data(), length);
        auto buf = reinterpret_cast<const uint8_t *>(padded.data());

        for (auto implName : { "icelake", "haswell", "westmere", "fallback" })
        {
            auto impl = get_available_implementations()[implName];

            if (impl == nullptr || impl->supported_by_runtime_system() == false)
                continue;

            get_active_implementation() = impl;

            dom::parser parser;
            if (parser.allocate(length) != SUCCESS)
                return 2;

            Measure(name, implName, "utf8 validation", length, [&] {
                auto ok = impl->validate_utf8(padded.data(), length);
                sink = sink + ok;
                return ok;
            });

            Measure(name, implName, "stage 1", length, [&] {
                auto error = parser.implementation->stage1(buf, length, stage1_mode::regular);
                sink = sink + parser.implementation->n_structural_indexes;
                return error == SUCCESS;
            });

            Measure(name, implName, "parse (stage 1 + 2)", length, [&] {
                auto error = parser.parse(buf, length, false).error();
                return error == SUCCESS;
            });
        }
    }

    return 0;
}
