// updater.xex: finishes an app's update once the app has ended, when no file of it is in use. It is in the app's
// folder as updater\updater.xex; the app writes updater\update.job, the list of what to do with its files, and starts
// this. It does each step in turn, then starts the app again.
//
// update.job is text, a step a line, the step's name and its paths separated by tabs. A path is a file or folder of
// the app, from its folder, with / between names; nothing outside the app's folder can be named.
//
//   adk360-job 1               the first line
//   mkdir <folder>             makes a folder, and the ones above it; fine when it is there
//   move <from> <to>           moves a file or a folder; refused when there's something at <to>
//   replace <from> <to>        moves a file over the one at <to>
//   copy <from> <to>           copies a file over the one at <to>
//   delete <file>              fine when there's none
//   rmdir <folder>             an empty folder; fine when there's none
//   rmtree <folder>            a folder and everything in it; fine when there's none
//   launch <file>              what to start at the end, in place of default.xex
//   # ...                      a comment
//
// A ? before a step's name (?rmtree old) has the job go on when that step fails. Any other failure ends the job there:
// what was done stays done, the rest is left, and the app is started all the same, to say so. Every line is read
// before the first step is taken: a job with a line that isn't a step, or a path outside the app, isn't started.
//
// update.done has a byte for each step done, written through to the drive before the next step starts, so a job cut
// short (the power) goes on where it stopped: a move whose file is no longer at <from> and is at <to> was done. When
// every step is done, update.job becomes update.last and update.done goes. A job that failed, or wasn't started,
// becomes update.failed, with update.done as it was: the app, started again, finds no job to hand over a second time,
// and says so instead. updater.log, here, says what happened.
//
// make test builds it for the PC, where tests/updater_vectors.py runs the same jobs through it and through the kit's
// managed runner (library/Adk360.Platform/UpdateJob.cs), which has to agree with this in every step.
#include <dirent.h>
#include <errno.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

#ifdef UPDATER_HOST
// On a PC, for the tests: started as updater <app's folder>/updater/updater, it logs to stdout and starts nothing.
#define SEP '/'
static const char *ExLoadedImageName;
static void xsdk_log_write(const char *format, ...)
{
	va_list arguments;
	va_start(arguments, format);
	(void)vprintf(format, arguments);
	va_end(arguments);
	(void)putchar('\n');
}
static int xsdk_launch(const char *path, const void *data, unsigned size)
{
	(void)data;
	(void)size;
	(void)printf("launch: %s\n", path);
	exit(0);
}
#else
#define SEP '\\'
#include "xsdk/kernel.h"
#include "xsdk/log.h"
#include "xsdk/xam.h"
#endif

enum { PATH_BYTES = 512, FOLDER_BYTES = 300, MAX_JOB_BYTES = 4 << 20, COPY_BYTES = 64 << 10, NAME_BYTES = 42 };

#define FIRST_LINE "adk360-job 1"

// The folder this runs from and the app's, the one above it: device paths, each with its closing backslash. Names by
// device, not through game:, are the ones the kernel takes as a rename's target in another folder.
static char own_folder[FOLDER_BYTES];
static char app_folder[FOLDER_BYTES];

static bool exists(const char *path)
{
	struct stat info;
	return stat(path, &info) == 0;
}

static bool is_folder(const char *path)
{
	struct stat info;
	return stat(path, &info) == 0 && S_ISDIR(info.st_mode);
}

// The app's file or folder a step names, as a device path; false for a name that isn't inside the app's folder.
static bool path_of(const char *relative, char out[PATH_BYTES])
{
	const size_t length = strlen(relative);
	if (length == 0 || relative[0] == '/' || relative[length - 1] == '/' ||
		strlen(app_folder) + length + 1 > PATH_BYTES)
		return false;
	for (const char *name = relative; *name;) {
		const size_t bytes = strcspn(name, "/");
		if (bytes == 0 || bytes > NAME_BYTES || (bytes == 1 && name[0] == '.') ||
			(bytes == 2 && name[0] == '.' && name[1] == '.'))
			return false;
		for (size_t i = 0; i < bytes; i++) {
			const unsigned char c = (unsigned char)name[i];
			if (c < 0x20 || strchr("\\:*?\"<>|", c))
				return false;
		}
		name += bytes + (name[bytes] == '/');
	}
	const size_t folder_bytes = strlen(app_folder);
	memcpy(out, app_folder, folder_bytes);
	memcpy(out + folder_bytes, relative, length + 1);
	for (char *c = out + folder_bytes; *c; c++) {
		if (*c == '/')
			*c = SEP;
	}
	return true;
}

// Makes a folder and the ones above it, down from the app's.
static int make_folders(const char *path)
{
	char part[PATH_BYTES];
	(void)snprintf(part, sizeof part, "%s", path);
	for (char *c = part + strlen(app_folder); ; c++) {
		if (*c != SEP && *c != '\0')
			continue;
		const char kept = *c;
		*c = '\0';
		if (!is_folder(part) && mkdir(part, 0777) != 0 && !is_folder(part))
			return -1;
		if (!kept)
			return 0;
		*c = kept;
	}
}

static int make_parent(const char *path)
{
	char parent[PATH_BYTES];
	(void)snprintf(parent, sizeof parent, "%s", path);
	char *const name = strrchr(parent, SEP);
	if (!name || (size_t)(name - parent) < strlen(app_folder))
		return 0;
	*name = '\0';
	return make_folders(parent);
}

static int move(const char *from, const char *to, bool replace)
{
	if (!exists(from)) {
		// Done before the job was cut short, when it's at the new name.
		if (exists(to))
			return 0;
		errno = ENOENT;
		return -1;
	}
	if (exists(to)) {
		if (!replace) {
			errno = EEXIST;
			return -1;
		}
		if (unlink(to) != 0)
			return -1;
	}
	if (make_parent(to) != 0)
		return -1;
	return rename(from, to);
}

static int copy(const char *from, const char *to)
{
	static char buffer[COPY_BYTES];
	FILE *in = fopen(from, "rb");
	if (!in)
		return -1;
	if (make_parent(to) != 0) {
		(void)fclose(in);
		return -1;
	}
	FILE *out = fopen(to, "wb");
	if (!out) {
		const int error = errno;
		(void)fclose(in);
		errno = error;
		return -1;
	}
	bool ok = true;
	for (size_t got; ok && (got = fread(buffer, 1, sizeof buffer, in)) > 0;)
		ok = fwrite(buffer, 1, got, out) == got;
	ok = ok && !ferror(in) && fflush(out) == 0 && fsync(fileno(out)) == 0;
	const int error = errno;
	(void)fclose(in);
	ok = fclose(out) == 0 && ok;
	if (!ok)
		errno = error ? error : EIO;
	return ok ? 0 : -1;
}

static int remove_file(const char *path)
{
	return exists(path) ? unlink(path) : 0;
}

static int remove_folder(const char *path)
{
	return exists(path) ? rmdir(path) : 0;
}

static int remove_tree(const char *path)
{
	if (!exists(path))
		return 0;
	if (!is_folder(path))
		return unlink(path);
	DIR *folder = opendir(path);
	if (!folder)
		return -1;
	int result = 0;
	for (struct dirent *entry; result == 0 && (entry = readdir(folder));) {
		if (strcmp(entry->d_name, ".") == 0 || strcmp(entry->d_name, "..") == 0)
			continue;
		char inside[PATH_BYTES];
		if ((size_t)snprintf(inside, sizeof inside, "%s%c%s", path, SEP, entry->d_name) >= sizeof inside) {
			errno = ENAMETOOLONG;
			result = -1;
		} else {
			result = remove_tree(inside);
		}
	}
	const int error = errno;
	(void)closedir(folder);
	errno = error;
	return result == 0 ? rmdir(path) : -1;
}

// One step: its name, then its paths. Returns 0, or -1 with errno; -2 for a line that isn't a step. With check, nothing
// is done: only whether the line is a step is told.
static int run(char *line, char launch[PATH_BYTES], bool check)
{
	char *fields[3] = { NULL, NULL, NULL };
	int count = 0;
	char *field = line;
	for (; field && count < 3; count++) {
		fields[count] = field;
		field = strchr(field, '\t');
		if (field)
			*field++ = '\0';
	}
	// More fields than any step takes.
	if (field)
		return -2;
	char first[PATH_BYTES];
	char second[PATH_BYTES];
	const char *const name = fields[0];
	const bool two = strcmp(name, "move") == 0 || strcmp(name, "replace") == 0 || strcmp(name, "copy") == 0;
	if (count != (two ? 3 : 2) || !path_of(fields[1], first) || (two && !path_of(fields[2], second)))
		return -2;
	if (check) {
		static const char *const names[] = { "mkdir", "move", "replace", "copy", "delete", "rmdir", "rmtree", "launch" };
		for (size_t i = 0; i < sizeof names / sizeof names[0]; i++) {
			if (strcmp(name, names[i]) == 0)
				return 0;
		}
		return -2;
	}
	if (strcmp(name, "mkdir") == 0)
		return make_folders(first);
	if (strcmp(name, "move") == 0)
		return move(first, second, false);
	if (strcmp(name, "replace") == 0)
		return move(first, second, true);
	if (strcmp(name, "copy") == 0)
		return copy(first, second);
	if (strcmp(name, "delete") == 0)
		return remove_file(first);
	if (strcmp(name, "rmdir") == 0)
		return remove_folder(first);
	if (strcmp(name, "rmtree") == 0)
		return remove_tree(first);
	if (strcmp(name, "launch") == 0) {
		(void)snprintf(launch, PATH_BYTES, "%s", first);
		return 0;
	}
	return -2;
}

static char *read_job(const char *path)
{
	FILE *file = fopen(path, "rb");
	if (!file)
		return NULL;
	char *text = malloc(MAX_JOB_BYTES + 1);
	const size_t bytes = text ? fread(text, 1, MAX_JOB_BYTES + 1, file) : 0;
	(void)fclose(file);
	if (!text || bytes > MAX_JOB_BYTES) {
		free(text);
		errno = EFBIG;
		return NULL;
	}
	text[bytes] = '\0';
	return text;
}

static bool do_job(const char *job, const char *done, const char *last, char launch[PATH_BYTES]);

// Does the steps not yet done. True when the job is done, or there was none.
static bool run_job(char launch[PATH_BYTES])
{
	char job[PATH_BYTES], done[PATH_BYTES], last[PATH_BYTES], failed[PATH_BYTES];
	(void)snprintf(job, sizeof job, "%supdate.job", own_folder);
	(void)snprintf(done, sizeof done, "%supdate.done", own_folder);
	(void)snprintf(last, sizeof last, "%supdate.last", own_folder);
	(void)snprintf(failed, sizeof failed, "%supdate.failed", own_folder);
	const bool ok = do_job(job, done, last, launch);
	// A job left as it is would be handed over again by the app that finds it: put aside, it's the app's to report.
	if (!ok && exists(job)) {
		(void)remove_file(failed);
		if (rename(job, failed) != 0)
			xsdk_log_write("updater: update.job not put aside as update.failed (errno %d)", errno);
	} else if (ok) {
		(void)remove_file(failed);
	}
	return ok;
}

static bool do_job(const char *job, const char *done, const char *last, char launch[PATH_BYTES])
{
	char *text = read_job(job);
	if (!text) {
		xsdk_log_write("updater: no update.job to do (errno %d)", errno);
		return true;
	}
	struct stat info;
	const long done_before = stat(done, &info) == 0 ? (long)info.st_size : 0;
	FILE *progress = fopen(done, "ab");
	if (!progress) {
		xsdk_log_write("updater: update.done can't be written (errno %d): nothing done", errno);
		free(text);
		return false;
	}
	// Read through once before anything is done, on a copy: reading a line cuts it up.
	char *copy = malloc(strlen(text) + 1);
	if (!copy) {
		xsdk_log_write("updater: no memory to read update.job: nothing done");
		(void)fclose(progress);
		free(text);
		return false;
	}
	strcpy(copy, text);
	long line_number = 0, bad = 0;
	for (char *line = copy, *next; line; line = next) {
		next = strchr(line, '\n');
		if (next)
			*next++ = '\0';
		line[strcspn(line, "\r")] = '\0';
		if (line_number++ == 0 || line[0] == '\0' || line[0] == '#')
			continue;
		char unused[PATH_BYTES];
		if (run(line + (line[0] == '?'), unused, true) != 0) {
			xsdk_log_write("updater: line %ld of update.job isn't a step this reads", line_number);
			bad++;
		}
	}
	free(copy);
	if (bad) {
		xsdk_log_write("updater: nothing done");
		(void)fclose(progress);
		free(text);
		return false;
	}
	bool ok = true, first_line = true;
	long step = 0, did = 0;
	for (char *line = text, *next; ok && line; line = next) {
		next = strchr(line, '\n');
		if (next)
			*next++ = '\0';
		line[strcspn(line, "\r")] = '\0';
		if (first_line) {
			first_line = false;
			// A byte order mark, as an editor may put there, isn't part of it.
			if (strncmp(line, "\xEF\xBB\xBF", 3) == 0)
				line += 3;
			if (strcmp(line, FIRST_LINE) != 0) {
				xsdk_log_write("updater: update.job doesn't start with \"%s\": nothing done", FIRST_LINE);
				ok = false;
			}
			continue;
		}
		if (line[0] == '\0' || line[0] == '#')
			continue;
		const bool optional = line[0] == '?';
		char shown[160];
		(void)snprintf(shown, sizeof shown, "%s", line);
		for (char *c = shown; *c; c++) {
			if (*c == '\t')
				*c = ' ';
		}
		const bool was_done = step++ < done_before;
		// What to start is in the job's own words, done before or not.
		if (was_done && strncmp(line + optional, "launch\t", 7) != 0)
			continue;
		const int result = run(line + optional, launch, false);
		if (was_done)
			continue;
		if (result == -2) {
			xsdk_log_write("updater: step %ld isn't one this reads: %s", step, shown);
			ok = false;
		} else if (result != 0 && !optional) {
			xsdk_log_write("updater: step %ld failed (errno %d): %s", step, errno, shown);
			ok = false;
		} else {
			if (result != 0)
				xsdk_log_write("updater: step %ld failed (errno %d) and may: %s", step, errno, shown);
			if (fputc('.', progress) == EOF || fflush(progress) != 0 || fsync(fileno(progress)) != 0) {
				xsdk_log_write("updater: update.done not written after step %ld (errno %d)", step, errno);
				ok = false;
			}
			did++;
		}
	}
	(void)fclose(progress);
	free(text);
	xsdk_log_write("updater: %ld steps, %ld done before, %ld done now%s", step, done_before > step ? step : done_before, did,
		ok ? "" : "; the rest is left");
	if (ok) {
		(void)remove_file(last);
		if (rename(job, last) != 0 || remove_file(done) != 0) {
			xsdk_log_write("updater: update.job not put away (errno %d)", errno);
			return false;
		}
	}
	return ok;
}

// Off as built: with the GPU taken, the console's boot animation, still on screen under a job started as the
// console came up, shrinks into a corner, which looks worse than the screen left as it was. make SPLASH=1 builds it in.
#if defined(UPDATER_SPLASH) && !defined(UPDATER_HOST)
// The app's splash screen while the job is done, as the app's own start shows it: splash.raw in the app's folder (8
// bytes, the width and height, big-endian; then each pixel, 0x00RRGGBB, row by row, at most 1280x720), read whole
// before the first step, as the job may bring a new one. The app started at the end fades its own in from this one.
// Without the file, or where the display isn't one the splash takes, the screen stays as it was: the job is done all
// the same.
#include "xsdk/gpu.h"
#include "xsdk/splash.h"
static void show_splash(void)
{
	enum { SCREEN_WIDTH = 1280, SCREEN_HEIGHT = 720 };
	char path[PATH_BYTES];
	(void)snprintf(path, sizeof path, "%ssplash.raw", app_folder);
	FILE *const file = fopen(path, "rb");
	if (!file)
		return;
	// Unbuffered, so the pixels come in one read.
	(void)setvbuf(file, NULL, _IONBF, 0);
	uint32_t size[2];
	uint32_t *pixels = NULL;
	if (fread(size, sizeof size, 1, file) == 1 && size[0] && size[1] && size[0] <= SCREEN_WIDTH &&
		size[1] <= SCREEN_HEIGHT) {
		const size_t count = (size_t)size[0] * size[1];
		pixels = malloc(count * sizeof *pixels);
		if (pixels && fread(pixels, sizeof *pixels, count, file) != count) {
			free(pixels);
			pixels = NULL;
		}
	}
	(void)fclose(file);
	if (!pixels) {
		xsdk_log_write("updater: splash.raw isn't a picture this shows");
		return;
	}
	// The GPU first: until it is taken, whatever showed before keeps the screen.
	NTSTATUS status = xsdk_gpu_open();
	if (NT_SUCCESS(status)) {
		xsdk_splash_set_image(pixels, size[0], size[1]);
		status = xsdk_splash_begin();
		xsdk_splash_set_image(NULL, 0, 0);
	}
	free(pixels);
	xsdk_log_write("updater: splash %ux%u: 0x%08X", (unsigned)size[0], (unsigned)size[1], (unsigned)status);
}
#endif

#ifdef UPDATER_HOST
int main(int count, char **arguments)
{
	if (count != 2) {
		(void)fprintf(stderr, "updater <app's folder>/updater/updater\n");
		return 3;
	}
	ExLoadedImageName = arguments[1];
#else
int main(void)
{
#endif
	const char *const name = strrchr(ExLoadedImageName, SEP);
	if (!name || (size_t)(name - ExLoadedImageName) + 2 > sizeof own_folder) {
		xsdk_log_write("updater: no folder in %s", ExLoadedImageName);
		return 1;
	}
	(void)snprintf(own_folder, sizeof own_folder, "%.*s", (int)(name - ExLoadedImageName) + 1, ExLoadedImageName);
	(void)snprintf(app_folder, sizeof app_folder, "%.*s", (int)(name - ExLoadedImageName), ExLoadedImageName);
	char *const above = strrchr(app_folder, SEP);
	if (!above || above == app_folder) {
		xsdk_log_write("updater: %s isn't in a folder of an app's", ExLoadedImageName);
		return 1;
	}
	above[1] = '\0';
	xsdk_log_write("updater: the app is in %s", app_folder);
#if defined(UPDATER_SPLASH) && !defined(UPDATER_HOST)
	show_splash();
#endif
	char launch[PATH_BYTES];
	(void)snprintf(launch, sizeof launch, "%sdefault.xex", app_folder);
	const bool done = run_job(launch);
	if (!exists(launch)) {
		xsdk_log_write("updater: nothing to start at %s", launch);
		return 1;
	}
	xsdk_log_write("updater: starting %s", launch);
	(void)xsdk_launch(launch, NULL, 0);
	xsdk_log_write("updater: it didn't start (errno %d)", errno);
	return done ? 2 : 1;
}
