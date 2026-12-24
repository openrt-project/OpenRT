/*
 * Checks one built set of the libraries on the system it is for: what they say about themselves, that they can read what
 * formats.txt names and nothing else, and that they decode the videos in videos/ the way the game reads them, through
 * functions of the program. build.sh compiles it with the version it expects.
 *
 * usage: ffmpeg-check <videos folder> <formats.txt>
 */
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <libavcodec/avcodec.h>
#include <libavcodec/bsf.h>
#include <libavformat/avformat.h>
#include <libavutil/avutil.h>
#include <libswscale/swscale.h>

static int failures;

static void fail(const char *format, ...)
{
    va_list arguments;
    va_start(arguments, format);
    fputs("[ERROR] ERR_FFMPEG_CHECK: ", stdout);
    vprintf(format, arguments);
    putchar('\n');
    va_end(arguments);
    failures++;
}

/* ---- What the libraries say about themselves ---- */

static void check_library(const char *name, unsigned loaded, unsigned headers, unsigned major, const char *license,
                          const char *configuration)
{
    static const char *const forbidden[] = {
        "--enable-gpl", "--enable-version3", "--enable-nonfree", "--enable-lib", "/home/", "/Users/", "\\Users\\",
        "/tmp/",
    };
    static const char *const required[] = {
        "--disable-all", "--disable-autodetect", "--disable-network", "--disable-iamf",
    };
    size_t i;

    if (loaded != headers || loaded >> 16 != major)
        fail("%s reports version %u.%u.%u, not the one that was built", name, loaded >> 16, (loaded >> 8) & 255, loaded & 255);
    if (strcmp(license, "LGPL version 2.1 or later") != 0)
        fail("%s is under \"%s\"", name, license);
    for (i = 0; i < sizeof forbidden / sizeof *forbidden; i++)
        if (strstr(configuration, forbidden[i]))
            fail("%s was configured with %s", name, forbidden[i]);
    for (i = 0; i < sizeof required / sizeof *required; i++)
        if (!strstr(configuration, required[i]))
            fail("%s was configured without %s", name, required[i]);
}

static void check_libraries(void)
{
    if (strcmp(av_version_info(), EXPECT_VERSION) != 0)
        fail("this is FFmpeg %s, not %s", av_version_info(), EXPECT_VERSION);
    check_library("avutil", avutil_version(), LIBAVUTIL_VERSION_INT, EXPECT_AVUTIL, avutil_license(), avutil_configuration());
    check_library("swscale", swscale_version(), LIBSWSCALE_VERSION_INT, EXPECT_SWSCALE, swscale_license(),
                  swscale_configuration());
    check_library("avcodec", avcodec_version(), LIBAVCODEC_VERSION_INT, EXPECT_AVCODEC, avcodec_license(),
                  avcodec_configuration());
    check_library("avformat", avformat_version(), LIBAVFORMAT_VERSION_INT, EXPECT_AVFORMAT, avformat_license(),
                  avformat_configuration());
}

/* ---- What they can read ---- */

#define MAX_FORMATS 64

struct format {
    char kind[16];
    char name[64];
    int found;
};

static struct format formats[MAX_FORMATS];
static int format_count;

static int read_formats(const char *path)
{
    char line[256];
    FILE *file = fopen(path, "r");
    if (!file) {
        fail("cannot open %s", path);
        return 0;
    }
    while (fgets(line, sizeof line, file)) {
        char kind[16], configured[64], reported[64];
        int words = sscanf(line, "%15s %63s %63s", kind, configured, reported);
        if (words < 2 || kind[0] == '#')
            continue;
        if (format_count == MAX_FORMATS) {
            fail("%s names more than %d formats", path, MAX_FORMATS);
            break;
        }
        snprintf(formats[format_count].kind, sizeof formats[0].kind, "%s", kind);
        snprintf(formats[format_count].name, sizeof formats[0].name, "%s", words > 2 ? reported : configured);
        format_count++;
    }
    fclose(file);
    return format_count > 0;
}

static void found(const char *kind, const char *name)
{
    int i;
    for (i = 0; i < format_count; i++)
        if (strcmp(formats[i].kind, kind) == 0 && strcmp(formats[i].name, name) == 0) {
            formats[i].found = 1;
            return;
        }
    fail("has the %s %s, which formats.txt does not name", kind, name);
}

static void check_formats(void)
{
    const AVCodec *codec;
    const AVInputFormat *demuxer;
    const AVCodecParser *parser;
    const AVBitStreamFilter *filter;
    const char *protocol;
    void *state;
    int i, output;

    for (state = NULL; (codec = av_codec_iterate(&state));) {
        if (av_codec_is_encoder(codec))
            fail("has the encoder %s", codec->name);
        else
            found("decoder", codec->name);
    }
    for (state = NULL; (demuxer = av_demuxer_iterate(&state));)
        found("demuxer", demuxer->name);
    for (state = NULL; (parser = av_parser_iterate(&state));)
        found("parser", avcodec_get_name(parser->codec_ids[0]));
    for (state = NULL; (filter = av_bsf_iterate(&state));)
        found("bsf", filter->name);

    state = NULL;
    if (av_muxer_iterate(&state))
        fail("can write files");
    for (output = 0; output <= 1; output++)
        for (state = NULL; (protocol = avio_enum_protocols(&state, output));)
            fail("opens %s: addresses on its own", protocol);

    for (i = 0; i < format_count; i++)
        if (!formats[i].found)
            fail("lacks the %s %s", formats[i].kind, formats[i].name);
}

/* ---- Reading videos ---- */

enum {
    FRAMES = 10,
    PICTURE_WIDTH = 32,
    PICTURE_HEIGHT = 24,
    TOLERANCE = 10,
    IO_BUFFER = 4096,
};

struct memory {
    const uint8_t *data;
    int64_t size;
    int64_t position;
};

static int read_memory(void *opaque, uint8_t *buffer, int size)
{
    struct memory *memory = opaque;
    int64_t left = memory->size - memory->position;
    if (left <= 0)
        return AVERROR_EOF;
    if (size > left)
        size = (int)left;
    memcpy(buffer, memory->data + memory->position, (size_t)size);
    memory->position += size;
    return size;
}

static int64_t seek_memory(void *opaque, int64_t offset, int whence)
{
    struct memory *memory = opaque;
    if (whence & AVSEEK_SIZE)
        return memory->size;
    whence &= ~AVSEEK_FORCE;
    if (whence == SEEK_CUR)
        offset += memory->position;
    else if (whence == SEEK_END)
        offset += memory->size;
    if (offset < 0 || offset > memory->size)
        return AVERROR(EINVAL);
    memory->position = offset;
    return offset;
}

/* Frame n of the videos is gray of brightness 24 n + 16 on the left and red on the right. */
static int is_picture(const uint8_t *pixels, int number)
{
    const uint8_t *left = pixels + (PICTURE_HEIGHT / 2 * PICTURE_WIDTH + PICTURE_WIDTH / 4) * 3;
    const uint8_t *right = pixels + (PICTURE_HEIGHT / 2 * PICTURE_WIDTH + PICTURE_WIDTH * 3 / 4) * 3;
    const int expected[6] = { 24 * number + 16, 24 * number + 16, 24 * number + 16, 255, 0, 0 };
    int i;
    for (i = 0; i < 6; i++) {
        int value = i < 3 ? left[i] : right[i - 3];
        if (abs(value - expected[i]) > TOLERANCE)
            return 0;
    }
    return 1;
}

struct result {
    int frames;
    int wrong_pictures;
};

/*
 * Decodes the whole video, each frame scaled to PICTURE_WIDTH x PICTURE_HEIGHT in RGB. Returns 0 at a clean end and
 * FFmpeg's error otherwise; the frames read until then are counted.
 */
static int decode(const uint8_t *data, int64_t size, struct result *result)
{
    static uint8_t pixels[PICTURE_WIDTH * PICTURE_HEIGHT * 3 + 64];
    struct memory memory = { data, size, 0 };
    AVFormatContext *format = NULL;
    AVIOContext *io = NULL;
    AVCodecContext *codec = NULL;
    AVDictionary *options = NULL;
    AVPacket *packet = av_packet_alloc();
    AVFrame *frame = av_frame_alloc();
    struct SwsContext *scaler = NULL;
    const AVCodec *decoder;
    uint8_t *buffer = av_malloc(IO_BUFFER);
    int64_t last = INT64_MIN;
    int error, stream, draining = 0;

    result->frames = 0;
    result->wrong_pictures = 0;
    error = AVERROR(ENOMEM);
    if (!packet || !frame || !buffer)
        goto done;
    io = avio_alloc_context(buffer, IO_BUFFER, 0, &memory, read_memory, NULL, seek_memory);
    if (!io)
        goto done;
    buffer = NULL;
    format = avformat_alloc_context();
    if (!format)
        goto done;
    format->pb = io;
    av_dict_set(&options, "protocol_whitelist", "none", 0);
    error = avformat_open_input(&format, NULL, NULL, &options);
    av_dict_free(&options);
    if (error < 0)
        goto done;
    error = avformat_find_stream_info(format, NULL);
    if (error < 0)
        goto done;
    stream = av_find_best_stream(format, AVMEDIA_TYPE_VIDEO, -1, -1, NULL, 0);
    if (stream < 0) {
        error = stream;
        goto done;
    }
    decoder = avcodec_find_decoder(format->streams[stream]->codecpar->codec_id);
    if (!decoder) {
        error = AVERROR_DECODER_NOT_FOUND;
        goto done;
    }
    codec = avcodec_alloc_context3(decoder);
    if (!codec) {
        error = AVERROR(ENOMEM);
        goto done;
    }
    error = avcodec_parameters_to_context(codec, format->streams[stream]->codecpar);
    if (error < 0)
        goto done;
    error = avcodec_open2(codec, decoder, NULL);
    if (error < 0)
        goto done;

    for (;;) {
        error = avcodec_receive_frame(codec, frame);
        if (error == 0) {
            uint8_t *planes[4] = { pixels, NULL, NULL, NULL };
            int strides[4] = { PICTURE_WIDTH * 3, 0, 0, 0 };
            scaler = sws_getCachedContext(scaler, frame->width, frame->height, frame->format, PICTURE_WIDTH,
                                          PICTURE_HEIGHT, AV_PIX_FMT_RGB24, SWS_BILINEAR, NULL, NULL, NULL);
            if (!scaler || sws_scale(scaler, (const uint8_t *const *)frame->data, frame->linesize, 0, frame->height,
                                     planes, strides) != PICTURE_HEIGHT) {
                error = AVERROR(EINVAL);
                goto done;
            }
            if (!is_picture(pixels, result->frames) || frame->best_effort_timestamp <= last)
                result->wrong_pictures++;
            last = frame->best_effort_timestamp;
            result->frames++;
            continue;
        }
        if (error == AVERROR_EOF) {
            error = 0;
            goto done;
        }
        if (error != AVERROR(EAGAIN) || draining)
            goto done;
        error = av_read_frame(format, packet);
        if (error == AVERROR_EOF) {
            draining = 1;
            error = avcodec_send_packet(codec, NULL);
        } else if (error == 0) {
            if (packet->stream_index == stream)
                error = avcodec_send_packet(codec, packet);
            av_packet_unref(packet);
        }
        if (error < 0)
            goto done;
    }

done:
    sws_freeContext(scaler);
    avcodec_free_context(&codec);
    avformat_close_input(&format);
    if (io) {
        av_freep(&io->buffer);
        avio_context_free(&io);
    }
    av_free(buffer);
    av_frame_free(&frame);
    av_packet_free(&packet);
    return error;
}

static uint8_t *read_file(const char *folder, const char *name, int64_t *size)
{
    char path[1024];
    uint8_t *data;
    FILE *file;
    size_t read;

    snprintf(path, sizeof path, "%s/%s", folder, name);
    file = fopen(path, "rb");
    data = calloc(1, 65536);
    if (!file || !data) {
        fail("cannot open %s", path);
        if (file)
            fclose(file);
        free(data);
        return NULL;
    }
    read = fread(data, 1, 65536, file);
    fclose(file);
    *size = (int64_t)read;
    return data;
}

static void check_video(const char *folder, const char *name)
{
    struct result result;
    int64_t size;
    uint8_t *data = read_file(folder, name, &size);
    int error;

    if (!data)
        return;
    error = decode(data, size, &result);
    if (error < 0)
        fail("%s: %s", name, av_err2str(error));
    else if (result.frames != FRAMES || result.wrong_pictures > 0)
        fail("%s: %d frames of which %d are wrong, instead of %d right ones", name, result.frames, result.wrong_pictures,
             FRAMES);
    else
        printf("[INFO] %s: %d right frames\n", name, result.frames);

    /* A download that stopped halfway. An MP4 file keeps its index at the end, so nothing of it can be read; a WebM
       file plays until the cut. Neither may hang, crash or look complete. */
    error = decode(data, size / 2, &result);
    if (strstr(name, ".mp4") ? error >= 0 : result.frames >= FRAMES)
        fail("%s cut in half: %d frames and no error", name, result.frames);
    else
        printf("[INFO] %s cut in half: %d frames, %s\n", name, result.frames, error < 0 ? av_err2str(error) : "clean end");
    free(data);
}

int main(int argc, char **argv)
{
    if (argc != 3) {
        fprintf(stderr, "usage: ffmpeg-check <videos folder> <formats.txt>\n");
        return 64;
    }
    setvbuf(stdout, NULL, _IONBF, 0);
    /* The cut files make FFmpeg complain; what matters is what the calls return. */
    av_log_set_level(AV_LOG_QUIET);

    check_libraries();
    if (read_formats(argv[2]))
        check_formats();
    check_video(argv[1], "ten-frames-h264.mp4");
    check_video(argv[1], "ten-frames-vp9.webm");

    if (failures > 0) {
        printf("[ERROR] %d checks of FFmpeg %s failed\n", failures, av_version_info());
        return 1;
    }
    printf("[SUCCESS] FFmpeg %s reads what formats.txt names and nothing else\n", av_version_info());
    return 0;
}
