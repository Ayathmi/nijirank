#include <dlfcn.h>
#include <errno.h>
#include <fcntl.h>
#include <linux/videodev2.h>
#include <poll.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/ioctl.h>
#include <sys/mman.h>
#include <unistd.h>
#include "camera.h"

enum { capture = V4L2_BUF_TYPE_VIDEO_CAPTURE, buffers = 4 };
typedef struct {
    int fd, streaming;
    Mode mode;
    uint32_t stride;
    struct { void *data; size_t len; } maps[buffers];
    void *lib, *jpeg;
    int (*decode)(void *, const unsigned char *, unsigned long, unsigned char *, int, int, int, int, int);
    int (*destroy)(void *);
} Camera;

static int ctl(int fd, unsigned long request, void *p) {
    int result;
    do result = ioctl(fd, request, p); while (result < 0 && errno == EINTR);
    return result;
}

static int open_device(const char *id) {
    if (strncmp(id, "/dev/video", 10) || !id[10] || strspn(id+10, "0123456789") != strlen(id+10)) return -1;
    return open(id, O_RDWR | O_NONBLOCK | O_CLOEXEC);
}

NR int nr_devices(Device *out, int capacity) {
    int count = 0;
    for (int i = 0; i < 256 && count < capacity; ++i) {
        snprintf(out[count].id, sizeof(out[count].id), "/dev/video%d", i);
        int fd = open_device(out[count].id);
        if (fd < 0) continue;
        struct v4l2_capability cap = {0};
        if (!ctl(fd, VIDIOC_QUERYCAP, &cap)) {
            unsigned flags = cap.capabilities & V4L2_CAP_DEVICE_CAPS ? cap.device_caps : cap.capabilities;
            if ((flags & V4L2_CAP_VIDEO_CAPTURE) && (flags & V4L2_CAP_STREAMING)) {
                snprintf(out[count].name, sizeof(out[count].name), "%.32s (video%d)", cap.card, i);
                ++count;
            }
        }
        close(fd);
    }
    return count;
}

static int intervals(int fd, uint32_t code, int w, int h, Mode *out, int capacity) {
    int count = 0;
    struct v4l2_frmivalenum e = {.pixel_format=code, .width=w, .height=h};
    for (; count < capacity && !ctl(fd, VIDIOC_ENUM_FRAMEINTERVALS, &e); ++e.index) {
        if (e.type != V4L2_FRMIVAL_TYPE_DISCRETE) {
            // The endpoints of a continuous or stepped interval are reported by the driver.
            struct v4l2_fract values[] = {e.stepwise.min, e.stepwise.max};
            for (int i = 0; i < 2 && count < capacity; ++i) {
                Mode m = {w, h, values[i].denominator, values[i].numerator, code};
                if (valid(m)) out[count++] = m;
            }
            break;
        }
        Mode m = {w, h, e.discrete.denominator, e.discrete.numerator, code};
        if (valid(m)) out[count++] = m;
    }
    return count;
}

static int jpeg_support(Camera *c) {
    c->lib = dlopen("libturbojpeg.so.0", RTLD_NOW | RTLD_LOCAL);
    if (!c->lib) return 0;
    void *(*init)(void) = dlsym(c->lib, "tjInitDecompress");
    c->decode = dlsym(c->lib, "tjDecompress2");
    c->destroy = dlsym(c->lib, "tjDestroy");
    return init && c->decode && c->destroy && (c->jpeg = init()) != NULL;
}

NR int nr_modes(const char *id, Mode *out, int capacity) {
    int fd = open_device(id);
    if (fd < 0) return -1;
    Camera probe = {0};
    int jpeg = jpeg_support(&probe), count = 0;
    if (probe.jpeg) probe.destroy(probe.jpeg);
    if (probe.lib) dlclose(probe.lib);
    struct v4l2_fmtdesc f = {.type=capture};
    for (; count < capacity && !ctl(fd, VIDIOC_ENUM_FMT, &f); ++f.index) {
        uint32_t p = f.pixelformat;
        if (p != V4L2_PIX_FMT_YUYV && p != V4L2_PIX_FMT_UYVY && p != V4L2_PIX_FMT_NV12 &&
            p != V4L2_PIX_FMT_RGB24 && p != V4L2_PIX_FMT_BGR24 && !(jpeg && p == V4L2_PIX_FMT_MJPEG)) continue;
        struct v4l2_frmsizeenum s = {.pixel_format=p};
        for (; count < capacity && !ctl(fd, VIDIOC_ENUM_FRAMESIZES, &s); ++s.index) {
            if (s.type == V4L2_FRMSIZE_TYPE_DISCRETE) {
                count += intervals(fd, p, s.discrete.width, s.discrete.height, out+count, capacity-count);
            } else {
                struct v4l2_frmsize_stepwise range = s.stepwise;
                uint32_t sizes[][2] = {{range.min_width,range.min_height},{640,480},{1280,720},{1920,1080},
                    {2560,1440},{3840,2160},{range.max_width,range.max_height}};
                for (unsigned i = 0; i < sizeof(sizes)/sizeof(*sizes); ++i) {
                    uint32_t w = sizes[i][0], h = sizes[i][1];
                    if (w < range.min_width || h < range.min_height || w > range.max_width || h > range.max_height ||
                        (range.step_width && (w-range.min_width)%range.step_width) ||
                        (range.step_height && (h-range.min_height)%range.step_height)) continue;
                    count += intervals(fd, p, w, h, out+count, capacity-count);
                }
                break;
            }
        }
    }
    close(fd);
    return count;
}

NR void nr_close(void *handle) {
    Camera *c = handle;
    if (!c) return;
    int type = capture;
    if (c->streaming) ctl(c->fd, VIDIOC_STREAMOFF, &type);
    for (int i = 0; i < buffers; ++i)
        if (c->maps[i].data && c->maps[i].data != MAP_FAILED) munmap(c->maps[i].data, c->maps[i].len);
    if (c->jpeg) c->destroy(c->jpeg);
    if (c->lib) dlclose(c->lib);
    if (c->fd >= 0) close(c->fd);
    free(c);
}

NR void *nr_open(const char *id, const Mode *mode) {
    if (!valid(*mode)) return NULL;
    Camera *c = calloc(1, sizeof(*c));
    if (!c) return NULL;
    int fd = c->fd = open_device(id);
    if (fd < 0 || (mode->codec == V4L2_PIX_FMT_MJPEG && !jpeg_support(c))) goto failed;
    struct v4l2_format fmt = {.type=capture};
    fmt.fmt.pix.width = mode->width;
    fmt.fmt.pix.height = mode->height;
    fmt.fmt.pix.pixelformat = mode->codec;
    fmt.fmt.pix.field = V4L2_FIELD_ANY;
    if (ctl(fd, VIDIOC_S_FMT, &fmt)) goto failed;
    struct v4l2_streamparm parm = {.type=capture};
    parm.parm.capture.timeperframe = (struct v4l2_fract){mode->den, mode->num};
    if (ctl(fd, VIDIOC_S_PARM, &parm)) goto failed;
    struct v4l2_fract fps = parm.parm.capture.timeperframe;
    c->mode = (Mode){fmt.fmt.pix.width, fmt.fmt.pix.height, fps.denominator, fps.numerator, fmt.fmt.pix.pixelformat};
    c->stride = fmt.fmt.pix.bytesperline;
    if (!valid(c->mode) || !matches(c->mode, *mode)) goto failed;

    struct v4l2_requestbuffers req = {.count=buffers, .type=capture, .memory=V4L2_MEMORY_MMAP};
    if (ctl(fd, VIDIOC_REQBUFS, &req) || !req.count || req.count > buffers) goto failed;
    for (unsigned i = 0; i < req.count; ++i) {
        struct v4l2_buffer b = {.index=i,.type=capture,.memory=V4L2_MEMORY_MMAP};
        if (ctl(fd, VIDIOC_QUERYBUF, &b)) goto failed;
        c->maps[i].len = b.length;
        c->maps[i].data = mmap(NULL, b.length, PROT_READ | PROT_WRITE, MAP_SHARED, fd, b.m.offset);
        if (c->maps[i].data == MAP_FAILED || ctl(fd, VIDIOC_QBUF, &b)) goto failed;
    }
    int type = capture;
    if (ctl(fd, VIDIOC_STREAMON, &type)) goto failed;
    c->streaming = 1;
    return c;
failed:
    nr_close(c);
    return NULL;
}

static uint8_t clip(int x) { return x < 0 ? 0 : x > 255 ? 255 : x; }

static int decode(Camera *c, const uint8_t *src, size_t size, uint8_t *dst) {
    int w = c->mode.width, h = c->mode.height;
    uint32_t code = c->mode.codec;
    if (code == V4L2_PIX_FMT_MJPEG) // TJPF_RGBA = 7
        return c->decode(c->jpeg, src, size, dst, w, w*4, h, 7, 0) == 0;
    int rgb = code == V4L2_PIX_FMT_RGB24 || code == V4L2_PIX_FMT_BGR24;
    int nv12 = code == V4L2_PIX_FMT_NV12;
    size_t stride = c->stride;
    if ((!rgb && w % 2) || (nv12 && h % 2) || stride < (size_t)w * (rgb ? 3 : (nv12 ? 1 : 2)) ||
        size < stride * (nv12 ? h + h/2 : h)) return -1;
    for (int y = 0; y < h; y++) {
        const uint8_t *line = src + stride*y;
        for (int x = 0; x < w; x++, dst+=4) {
            dst[3] = 255;
            if (rgb) {
                int r = code == V4L2_PIX_FMT_RGB24 ? 0 : 2;
                dst[0] = line[x*3+r]; dst[1] = line[x*3+1]; dst[2] = line[x*3+2-r];
                continue;
            }
            int l, u, v;
            if (nv12) {
                const uint8_t *uv = src + stride*(h+y/2) + (x & ~1);
                l = line[x]; u = uv[0]; v = uv[1];
            } else {
                int offset = code == V4L2_PIX_FMT_UYVY;
                const uint8_t *pair = line + (x & ~1)*2;
                l = line[2*x+offset]; u = pair[1-offset]; v = pair[3-offset];
            }
            l = 298*(l-16)+128; u -= 128; v -= 128;
            dst[0] = clip((l+409*v)>>8);
            dst[1] = clip((l-100*u-208*v)>>8);
            dst[2] = clip((l+516*u)>>8);
        }
    }
    return 1;
}

NR int nr_read(void *handle, uint8_t *rgba, int capacity) {
    Camera *c = handle;
    if (capacity < c->mode.width*c->mode.height*4) return -1;
    struct pollfd wait = {.fd=c->fd, .events=POLLIN};
    int ready = poll(&wait, 1, 80);
    if (ready <= 0) return ready < 0 && errno != EINTR ? -1 : 0;
    struct v4l2_buffer b = {.type=capture,.memory=V4L2_MEMORY_MMAP};
    if (ctl(c->fd, VIDIOC_DQBUF, &b)) return errno == EAGAIN ? 0 : -1;
    if (b.index >= buffers || b.bytesused > c->maps[b.index].len) return -1;
    int status = b.flags & V4L2_BUF_FLAG_ERROR ? 0 : decode(c, c->maps[b.index].data, b.bytesused, rgba);
    return ctl(c->fd, VIDIOC_QBUF, &b) ? -1 : status;
}
