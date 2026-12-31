// Real-time VP9 profile 0. A single owner calls this API on the encoder thread.
#include <stdint.h>
#include <stdlib.h>
#include <vpx/vpx_encoder.h>
#include <vpx/vp8cx.h>

#ifdef _WIN32
#define NR __declspec(dllexport)
#else
#define NR __attribute__((visibility("default")))
#endif

typedef struct {
    vpx_codec_ctx_t codec;
    vpx_image_t image;
    int64_t pts;
} Encoder;

NR void nr_vp9_destroy(Encoder *e) {
    if (!e) return;
    if (e->codec.iface) vpx_codec_destroy(&e->codec);
    vpx_img_free(&e->image);
    free(e);
}

NR Encoder *nr_vp9_create(int width, int height) {
    if (width < 1 || height < 1 || width > 16384 || height > 16384 ||
        width * height > 1920 * 1080) return NULL;
    vpx_codec_enc_cfg_t cfg;
    vpx_codec_iface_t *vp9 = vpx_codec_vp9_cx();
    if (vpx_codec_enc_config_default(vp9, &cfg, 0)) return NULL;
    cfg.g_w = width;
    cfg.g_h = height;
    cfg.g_timebase.num = 1;
    cfg.g_timebase.den = 30;
    cfg.g_threads = width * height > 1280 * 720 ? 6 : 4;
    cfg.g_lag_in_frames = 0;
    cfg.g_pass = VPX_RC_ONE_PASS;
    cfg.rc_end_usage = VPX_CBR;
    cfg.rc_target_bitrate = 500 + (width * height) / 200;
    cfg.rc_min_quantizer = 4;
    cfg.rc_max_quantizer = 29;
    cfg.rc_dropframe_thresh = 0;
    cfg.kf_mode = VPX_KF_AUTO;
    cfg.kf_max_dist = 60;
    Encoder *e = calloc(1, sizeof(*e));
    if (!e) return NULL;
    if (!vpx_img_alloc(&e->image, VPX_IMG_FMT_I420, width, height, 32) ||
        vpx_codec_enc_init(&e->codec, vp9, &cfg, 0) ||
        vpx_codec_control(&e->codec, VP8E_SET_CPUUSED, 8) ||
        vpx_codec_control(&e->codec, VP9E_SET_TILE_COLUMNS, width >= 1024 ? 2 : 1) ||
        vpx_codec_control(&e->codec, VP9E_SET_ROW_MT, 1) ||
        vpx_codec_control(&e->codec, VP9E_SET_COLOR_SPACE, VPX_CS_BT_601) ||
        vpx_codec_control(&e->codec, VP9E_SET_COLOR_RANGE, VPX_CR_STUDIO_RANGE)) {
        nr_vp9_destroy(e);
        return NULL;
    }
    e->image.cs = VPX_CS_BT_601;
    e->image.range = VPX_CR_STUDIO_RANGE;
    return e;
}

// Preserve straight alpha verbatim in indexed PNG scanlines (filter 0).
// Weight subsampled chroma by coverage so invisible pixels do not darken cutout edges.
static int convert(vpx_image_t *img, const uint8_t *rgba, uint8_t *mask) {
    const int w = img->d_w, h = img->d_h;
    int different = 0;
    for (int y = 0; y < h; y += 2) {
        uint8_t *u = img->planes[1] + y/2 * img->stride[1];
        uint8_t *v = img->planes[2] + y/2 * img->stride[2];
        for (int dy = 0; dy < 2 && y+dy < h; dy++) mask[(y+dy)*(w+1)] = 0;
        for (int x = 0; x < w; x += 2) {
            int r = 0, g = 0, b = 0, weight = 0;
            for (int dy = 0; dy < 2 && y+dy < h; dy++) {
                uint8_t *luma = img->planes[0] + (y+dy)*img->stride[0];
                uint8_t *alpha = mask + (y+dy)*(w+1) + 1;
                const uint8_t *row = rgba + (y+dy)*w*4;
                for (int i = x; i < x+2 && i < w; i++) {
                    const uint8_t *p = row + i*4;
                    int a = p[3];
                    different |= a ^ rgba[3];
                    alpha[i] = (uint8_t)a;
                    luma[i] = (uint8_t)(16 + ((66*p[0] + 129*p[1] + 25*p[2] + 128) >> 8));
                    r += p[0]*a; g += p[1]*a; b += p[2]*a; weight += a;
                }
            }
            if (weight) {
                r = (r + weight/2) / weight;
                g = (g + weight/2) / weight;
                b = (b + weight/2) / weight;
            }
            u[x/2] = (uint8_t)(128 + ((-38*r - 74*g + 112*b + 128) >> 8));
            v[x/2] = (uint8_t)(128 + ((112*r - 94*g - 18*b + 128) >> 8));
        }
    }
    return different ? -1 : rgba[3];
}

// The output packet belongs to libvpx until the next call. Input and mask remain caller-owned.
NR int nr_vp9_encode(Encoder *e, const uint8_t *rgba, uint8_t *mask, int force_key,
                     const uint8_t **bytes, int *key, int *opacity) {
    *opacity = convert(&e->image, rgba, mask);
    if (vpx_codec_encode(&e->codec, &e->image, e->pts++, 1,
                         force_key ? VPX_EFLAG_FORCE_KF : 0, VPX_DL_REALTIME)) return -1;
    vpx_codec_iter_t it = NULL;
    const vpx_codec_cx_pkt_t *pkt;
    while ((pkt = vpx_codec_get_cx_data(&e->codec, &it)) != NULL) {
        if (pkt->kind != VPX_CODEC_CX_FRAME_PKT) continue;
        *key = (pkt->data.frame.flags & VPX_FRAME_IS_KEY) != 0;
        *bytes = pkt->data.frame.buf;
        return (int)pkt->data.frame.sz;
    }
    return -1;
}
