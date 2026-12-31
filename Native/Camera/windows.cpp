#define NOMINMAX
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <wrl/implements.h>
#include <memory>
#include "camera.h"

using namespace Microsoft::WRL;
constexpr DWORD video = static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM);

struct Runtime {
    HRESULT apartment = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    bool started = (SUCCEEDED(apartment) || apartment == RPC_E_CHANGED_MODE) && SUCCEEDED(MFStartup(MF_VERSION));
    ~Runtime() {
        if (started) MFShutdown();
        if (SUCCEEDED(apartment)) CoUninitialize();
    }
};

static bool utf8(IMFActivate *item, REFGUID key, char *output, int size) {
    wchar_t *value = nullptr;
    if (FAILED(item->GetAllocatedString(key, &value, nullptr))) return false;
    int n = WideCharToMultiByte(CP_UTF8, 0, value, -1, output, size, nullptr, nullptr);
    CoTaskMemFree(value);
    return n > 1;
}

NR int nr_devices(Device *out, int capacity) {
    Runtime runtime;
    ComPtr<IMFAttributes> attr;
    IMFActivate **items = nullptr;
    UINT32 length = 0;
    if (!runtime.started || FAILED(MFCreateAttributes(&attr, 1)) ||
        FAILED(attr->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID)) ||
        FAILED(MFEnumDeviceSources(attr.Get(), &items, &length))) return -1;
    int count = 0;
    for (UINT32 i = 0; i < length; i++) {
        if (count < capacity &&
            utf8(items[i], MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, out[count].id, sizeof(Device::id)) &&
            utf8(items[i], MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, out[count].name, sizeof(Device::name))) count++;
        items[i]->Release();
    }
    CoTaskMemFree(items);
    return count;
}

// Only one request may be pending. The callback owns its event even during device shutdown.
struct Callback final : RuntimeClass<RuntimeClassFlags<ClassicCom>, IMFSourceReaderCallback> {
    HANDLE arrived = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    HRESULT status = S_OK;
    bool changed = false;
    ComPtr<IMFSample> sample;
    ~Callback() { if (arrived) CloseHandle(arrived); }
    STDMETHODIMP OnReadSample(HRESULT hr, DWORD, DWORD flags, LONGLONG, IMFSample *frame) override {
        status = flags & (MF_SOURCE_READERF_ERROR | MF_SOURCE_READERF_ENDOFSTREAM) ? E_FAIL : hr;
        changed = (flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0;
        sample = frame;
        SetEvent(arrived);
        return S_OK;
    }
    STDMETHODIMP OnFlush(DWORD) override { return S_OK; }
    STDMETHODIMP OnEvent(DWORD, IMFMediaEvent *) override { return S_OK; }
};

struct Camera {
    Runtime runtime;
    ComPtr<IMFMediaSource> source;
    ComPtr<IMFSourceReaderEx> reader;
    ComPtr<Callback> callback;
    bool pending = false;
    LONG stride = 0;
    Mode mode{};

    ~Camera() {
        reader.Reset();
        if (source) source->Shutdown();
    }

    bool init(const char *id, bool capture) {
        wchar_t link[1024];
        ComPtr<IMFAttributes> attr;
        ComPtr<IMFSourceReader> base;
        if (!runtime.started || !MultiByteToWideChar(CP_UTF8, 0, id, -1, link, 1024) ||
            FAILED(MFCreateAttributes(&attr, 4)) ||
            FAILED(attr->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID)) ||
            FAILED(attr->SetString(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, link)) ||
            FAILED(MFCreateDeviceSource(attr.Get(), &source))) return false;
        attr->DeleteAllItems();
        if (capture) {
            callback = Make<Callback>();
            if (!callback || !callback->arrived ||
                FAILED(attr->SetUnknown(MF_SOURCE_READER_ASYNC_CALLBACK, callback.Get())) ||
                FAILED(attr->SetUINT32(MF_SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING, TRUE))) return false;
        }
        return SUCCEEDED(MFCreateSourceReaderFromMediaSource(source.Get(), attr.Get(), &base)) &&
               SUCCEEDED(base.As(&reader));
    }

    bool checkOutput() {
        ComPtr<IMFMediaType> actual;
        UINT32 width, height;
        GUID sub{};
        if (FAILED(reader->GetCurrentMediaType(video, &actual)) ||
            FAILED(actual->GetGUID(MF_MT_SUBTYPE, &sub)) || sub != MFVideoFormat_RGB32 ||
            FAILED(MFGetAttributeSize(actual.Get(), MF_MT_FRAME_SIZE, &width, &height)) ||
            width != (UINT32)mode.width || height != (UINT32)mode.height) return false;
        stride = (LONG)MFGetAttributeUINT32(actual.Get(), MF_MT_DEFAULT_STRIDE, -mode.width * 4);
        return abs(stride) >= mode.width * 4;
    }

    bool configure(IMFMediaType *native, Mode requested) {
        DWORD flags = 0;
        ComPtr<IMFMediaType> rgb;
        if (FAILED(reader->SetNativeMediaType(video, native, &flags)) ||
            FAILED(MFCreateMediaType(&rgb)) || FAILED(rgb->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video)) ||
            FAILED(rgb->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32)) ||
            FAILED(MFSetAttributeSize(rgb.Get(), MF_MT_FRAME_SIZE, requested.width, requested.height)) ||
            FAILED(MFSetAttributeRatio(rgb.Get(), MF_MT_FRAME_RATE, requested.num, requested.den)) ||
            FAILED(reader->SetCurrentMediaType(video, nullptr, rgb.Get()))) return false;
        mode = requested;
        return checkOutput();
    }

    int scan(Mode *out, int capacity, const Mode *requested) {
        int count = 0;
        for (DWORD i = 0; count < capacity; ++i) {
            ComPtr<IMFMediaType> type;
            if (FAILED(reader->GetNativeMediaType(video, i, &type))) break;
            GUID sub{};
            UINT32 w, h, n, d;
            if (FAILED(type->GetGUID(MF_MT_SUBTYPE, &sub)) ||
                FAILED(MFGetAttributeSize(type.Get(), MF_MT_FRAME_SIZE, &w, &h)) ||
                FAILED(MFGetAttributeRatio(type.Get(), MF_MT_FRAME_RATE, &n, &d))) continue;
            auto code = sub.Data1;
            if (sub == MFVideoFormat_RGB32) code = '4BGR';
            else if (sub == MFVideoFormat_RGB24) code = '3BGR';
            else if (sub == MFVideoFormat_ARGB32) code = 'ABGR';
            else if (!(sub == MFVideoFormat_MJPG || sub == MFVideoFormat_YUY2 || sub == MFVideoFormat_UYVY ||
                       sub == MFVideoFormat_NV12 || sub == MFVideoFormat_I420 || sub == MFVideoFormat_IYUV ||
                       sub == MFVideoFormat_YV12 || sub == MFVideoFormat_H264)) continue;
            Mode item{(int)w,(int)h,(int)n,(int)d,code};
            if (!valid(item)) continue;
            if (requested) {
                if (matches(item, *requested)) return configure(type.Get(), item) ? 1 : 0;
            } else out[count++] = item;
        }
        return count;
    }
};

NR int nr_modes(const char *id, Mode *out, int capacity) {
    Camera cam;
    return cam.init(id, false) ? cam.scan(out, capacity, nullptr) : -1;
}

NR void *nr_open(const char *id, const Mode *mode) {
    auto cam = std::make_unique<Camera>();
    if (!cam->init(id, true) || !cam->scan(nullptr, 1, mode)) return nullptr;
    return cam.release();
}

NR void nr_close(void *handle) { delete static_cast<Camera *>(handle); }

NR int nr_read(void *handle, uint8_t *rgba, int capacity) {
    auto &cam = *static_cast<Camera *>(handle);
    int width = cam.mode.width, height = cam.mode.height;
    if (capacity < width * height * 4) return -1;
    if (!cam.pending && FAILED(cam.reader->ReadSample(video, 0, nullptr, nullptr, nullptr, nullptr))) return -1;
    cam.pending = true;
    auto &cb = *cam.callback.Get();
    DWORD result = WaitForSingleObject(cb.arrived, 80);
    if (result == WAIT_TIMEOUT) return 0;
    cam.pending = false;
    if (result != WAIT_OBJECT_0 || FAILED(cb.status)) return -1;
    if (cb.changed && !cam.checkOutput()) return -1;
    if (!cb.sample) return 0;
    ComPtr<IMFMediaBuffer> buffer;
    HRESULT hr = cb.sample->ConvertToContiguousBuffer(&buffer);
    cb.sample.Reset();
    if (FAILED(hr)) return -1;
    ComPtr<IMF2DBuffer> surface;
    BYTE *start;
    LONG stride = cam.stride;
    if (SUCCEEDED(buffer.As(&surface))) {
        if (FAILED(surface->Lock2D(&start, &stride))) return -1;
    } else {
        DWORD size;
        if (FAILED(buffer->Lock(&start, nullptr, &size))) return -1;
        if ((int64_t)abs(stride) * height > size) { buffer->Unlock(); return -1; }
        if (stride < 0) start -= stride * (height - 1);
    }
    for (int y = 0; y < height; ++y) {
        const BYTE *src = start + stride * y;
        for (int x = 0; x < width; ++x, src += 4, rgba += 4) {
            rgba[0] = src[2]; rgba[1] = src[1]; rgba[2] = src[0]; rgba[3] = 255;
        }
    }
    if (surface) surface->Unlock2D(); else buffer->Unlock();
    return 1;
}
