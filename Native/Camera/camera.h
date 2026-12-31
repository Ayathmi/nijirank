#pragma once
#include <stdint.h>
#include <string.h>

#ifdef _WIN32
#define NR extern "C" __declspec(dllexport)
#else
#define NR __attribute__((visibility("default")))
#endif

// Native mode is an indivisible tuple. Frame rates are kept rational (e.g. 30000/1001).
typedef struct { char id[1024], name[256]; } Device;
typedef struct { int width, height, num, den; uint32_t codec; } Mode;

static inline int valid(Mode m) {
    return m.width > 0 && m.height > 0 && m.width <= 8192 && m.height <= 8192 &&
        m.num > 0 && m.den > 0 && m.codec;
}

static inline int matches(Mode a, Mode b) {
    return a.width == b.width && a.height == b.height && a.codec == b.codec &&
        (int64_t)a.num * b.den == (int64_t)b.num * a.den;
}

// Device identifiers are stable OS paths, not enumeration indices. All text is UTF-8.
// Open, read and close are confined to one worker thread. Frames are top-down, RGBA.
// Read returns 1 for a frame, 0 on timeout and a negative value for device failure.
NR int nr_devices(Device *out, int capacity);
NR int nr_modes(const char *id, Mode *out, int capacity);
NR void *nr_open(const char *id, const Mode *mode);
NR int nr_read(void *handle, uint8_t *rgba, int capacity);
NR void nr_close(void *handle);
