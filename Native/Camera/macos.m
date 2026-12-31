#import <AVFoundation/AVFoundation.h>
#import <CoreVideo/CoreVideo.h>
#import <dispatch/dispatch.h>
#include <pthread.h>
#include <stdlib.h>
#include <time.h>
#include "camera.h"

NR int nr_devices(Device *out, int capacity) {
    @autoreleasepool {
        int count = 0;
        NSArray *devices = [AVCaptureDevice devicesWithMediaType:AVMediaTypeVideo];
        for (NSUInteger i = 0; i < devices.count && count < capacity; i++) {
            AVCaptureDevice *device = [devices objectAtIndex:i];
            const char *uid = device.uniqueID.UTF8String;
            if (!uid || strlen(uid) >= sizeof(out[count].id)) continue;
            strlcpy(out[count].id, uid, sizeof(out[count].id));
            if (![device.localizedName getCString:out[count].name maxLength:sizeof(out[count].name)
                                        encoding:NSUTF8StringEncoding]) continue;
            count++;
        }
        return count;
    }
}

static AVCaptureDeviceFormat *scan(AVCaptureDevice *device, Mode *out, int capacity, int *count, const Mode *match) {
    NSArray *formats = device.formats;
    for (NSUInteger i = 0; i < formats.count; i++) {
        AVCaptureDeviceFormat *format = [formats objectAtIndex:i];
        CMVideoDimensions dimensions = CMVideoFormatDescriptionGetDimensions(format.formatDescription);
        uint32_t codec = __builtin_bswap32(CMFormatDescriptionGetMediaSubType(format.formatDescription));
        NSArray *ranges = format.videoSupportedFrameRateRanges;
        for (NSUInteger j = 0; j < ranges.count; j++) {
            AVFrameRateRange *range = [ranges objectAtIndex:j];
            CMTime rates[] = {range.minFrameDuration, range.maxFrameDuration, CMTimeMake(1,24),
                CMTimeMake(1,25), CMTimeMake(1,30), CMTimeMake(1,50), CMTimeMake(1,60)};
            for (unsigned k = 0; k < sizeof(rates)/sizeof(*rates); k++) {
                CMTime time = rates[k];
                if (time.value <= 0 || time.value > INT32_MAX || time.timescale < 1) continue;
                double fps = (double)time.timescale / time.value;
                if (k >= 2 && (fps < range.minFrameRate || fps > range.maxFrameRate)) continue;
                Mode mode = {dimensions.width, dimensions.height, time.timescale, (int)time.value, codec};
                if (!valid(mode)) continue;
                if (match) {
                    if (matches(*match, mode)) return format;
                } else if (*count < capacity) out[(*count)++] = mode;
            }
        }
    }
    return nil;
}

NR int nr_modes(const char *idString, Mode *out, int capacity) {
    @autoreleasepool {
        AVCaptureDevice *device = [AVCaptureDevice deviceWithUniqueID:[NSString stringWithUTF8String:idString]];
        int count = 0;
        scan(device, out, capacity, &count, NULL);
        return count;
    }
}

// Keep only a retained reference to the latest buffer, never an unbounded video queue.
@interface NRVideoSource : NSObject <AVCaptureVideoDataOutputSampleBufferDelegate> {
@public
    AVCaptureSession *session;
    AVCaptureVideoDataOutput *output;
    dispatch_queue_t queue;
    pthread_mutex_t lock;
    CVPixelBufferRef pending;
    Mode selected;
}
@end

@implementation NRVideoSource
- (void)captureOutput:(AVCaptureOutput *)unused didOutputSampleBuffer:(CMSampleBufferRef)sample
       fromConnection:(AVCaptureConnection *)connection {
    CVPixelBufferRef image = CMSampleBufferGetImageBuffer(sample);
    if (!image) return;
    pthread_mutex_lock(&lock);
    CVPixelBufferRef old = pending;
    pending = CVPixelBufferRetain(image);
    pthread_mutex_unlock(&lock);
    if (old) CVPixelBufferRelease(old);
}
@end

NR void nr_close(void *handle) {
    @autoreleasepool {
        NRVideoSource *source = (NRVideoSource *)handle;
        if (!source) return;
        [source->output setSampleBufferDelegate:nil queue:NULL];
        [source->session stopRunning];
        dispatch_sync(source->queue, ^{});
        dispatch_release(source->queue);
        pthread_mutex_destroy(&source->lock);
        if (source->pending) CVPixelBufferRelease(source->pending);
        [source->session release];
        [source->output release];
        [source release];
    }
}

NR void *nr_open(const char *idString, const Mode *mode) {
    @autoreleasepool {
        AVCaptureDevice *device = [AVCaptureDevice deviceWithUniqueID:[NSString stringWithUTF8String:idString]];
        AVCaptureDeviceFormat *format = scan(device, NULL, 0, NULL, mode);
        if (!format) return NULL;
        AVCaptureDeviceInput *input = [AVCaptureDeviceInput deviceInputWithDevice:device error:NULL];
        if (!input) return NULL;
        NRVideoSource *source = [[NRVideoSource alloc] init];
        pthread_mutex_init(&source->lock, NULL);
        source->selected = *mode;
        source->queue = dispatch_queue_create("nijirank.camera", DISPATCH_QUEUE_SERIAL);
        source->session = [[AVCaptureSession alloc] init];
        source->output = [[AVCaptureVideoDataOutput alloc] init];
        AVCaptureSession *session = source->session;
        [session beginConfiguration];
        BOOL ready = NO;
        if ([session canAddInput:input]) {
            [session addInput:input];
            if ([session canAddOutput:source->output]) {
                [session addOutput:source->output];
                source->output.videoSettings = [NSDictionary dictionaryWithObject:
                    [NSNumber numberWithUnsignedInt:kCVPixelFormatType_32BGRA]
                    forKey:(NSString *)kCVPixelBufferPixelFormatTypeKey];
                source->output.alwaysDiscardsLateVideoFrames = YES;
                [source->output setSampleBufferDelegate:source queue:source->queue];
                if ([device lockForConfiguration:NULL]) {
                    device.activeFormat = format;
                    CMTime duration = CMTimeMake(mode->den, mode->num);
                    device.activeVideoMinFrameDuration = duration;
                    device.activeVideoMaxFrameDuration = duration;
                    [device unlockForConfiguration];
                    ready = YES;
                }
            }
        }
        [session commitConfiguration];
        if (ready) [session startRunning];
        if (![session isRunning]) { nr_close(source); return NULL; }
        return source;
    }
}

NR int nr_read(void *handle, uint8_t *rgba, int capacity) {
    NRVideoSource *source = (NRVideoSource *)handle;
    pthread_mutex_lock(&source->lock);
    CVPixelBufferRef image = source->pending;
    source->pending = NULL;
    pthread_mutex_unlock(&source->lock);
    if (!image) {
        struct timespec delay = {0, 4000000};
        nanosleep(&delay, NULL);
        return 0;
    }
    int w = source->selected.width, h = source->selected.height;
    if (capacity < 4*w*h || CVPixelBufferGetWidth(image) != (size_t)w ||
        CVPixelBufferGetHeight(image) != (size_t)h ||
        CVPixelBufferGetPixelFormatType(image) != kCVPixelFormatType_32BGRA ||
        CVPixelBufferLockBaseAddress(image, kCVPixelBufferLock_ReadOnly)) {
        CVPixelBufferRelease(image);
        return -1;
    }
    const uint8_t *base = CVPixelBufferGetBaseAddress(image);
    size_t step = CVPixelBufferGetBytesPerRow(image);
    for (int y = 0; y < h; y++) {
        const uint8_t *src = base + y * step;
        for (int x = 0; x < w; x++, rgba+=4, src+=4) {
            rgba[0] = src[2]; rgba[1] = src[1]; rgba[2] = src[0]; rgba[3] = 255;
        }
    }
    CVPixelBufferUnlockBaseAddress(image, kCVPixelBufferLock_ReadOnly);
    CVPixelBufferRelease(image);
    return 1;
}
