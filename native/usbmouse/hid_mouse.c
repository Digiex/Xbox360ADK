#include "hid_mouse.h"

enum {
	DESCRIPTOR_INTERFACE = 4,
	DESCRIPTOR_ENDPOINT = 5,
	DESCRIPTOR_HID = 0x21,
	DESCRIPTOR_REPORT = 0x22,
	CLASS_HID = 3,
	PROTOCOL_MOUSE = 2,
	ENDPOINT_IN = 0x80,
	ENDPOINT_INTERRUPT = 3,

	PAGE_DESKTOP = 1,
	PAGE_BUTTON = 9,
	USAGE_MOUSE = 2,
	USAGE_X = 0x30,
	USAGE_Y = 0x31,
	USAGE_WHEEL = 0x38,

	MAX_USAGES = 16,
	MAX_DEPTH = 16,
	MAX_STACK = 4,
	MAX_BUTTONS = 16,
	MAX_FIELD_BITS = 16,
};

static uint32_t read_le(const uint8_t *bytes, uint32_t count)
{
	uint32_t value = 0;
	for (uint32_t i = 0; i < count; i++)
		value |= (uint32_t)bytes[i] << 8 * i;
	return value;
}

bool hid_find_mouse(const uint8_t *configuration, uint32_t bytes, HidMouseInterface *mouse)
{
	bool in_mouse = false;
	*mouse = (HidMouseInterface){ 0 };
	for (uint32_t at = 0; at + 2 <= bytes;) {
		const uint8_t *const d = configuration + at;
		const uint32_t length = d[0];
		if (length < 2 || length > bytes - at)
			return false;
		if (d[1] == DESCRIPTOR_INTERFACE && length >= 9) {
			// The first alternate setting is the one in use until another is asked for.
			in_mouse = d[3] == 0 && d[5] == CLASS_HID && d[7] == PROTOCOL_MOUSE;
			if (in_mouse)
				*mouse = (HidMouseInterface){ .interface_number = d[2] };
		} else if (d[1] == DESCRIPTOR_HID && in_mouse && length >= 9) {
			for (uint32_t i = 0; i < d[5] && 6 + 3 * i + 3 <= length; i++)
				if (d[6 + 3 * i] == DESCRIPTOR_REPORT)
					mouse->report_descriptor_bytes = read_le(d + 7 + 3 * i, 2);
		} else if (d[1] == DESCRIPTOR_ENDPOINT && in_mouse && length >= 7) {
			if ((d[2] & ENDPOINT_IN) && (d[3] & 3) == ENDPOINT_INTERRUPT) {
				mouse->endpoint_address = d[2];
				mouse->max_packet = read_le(d + 4, 2) & 0x7FF;
				mouse->interval = d[6];
				return mouse->max_packet != 0;
			}
		}
		at += length;
	}
	return false;
}

typedef struct {
	uint16_t page;
	uint8_t size, id;
	uint16_t count;
} Globals;

bool hid_parse_layout(const uint8_t *descriptor, uint32_t bytes, HidMouseLayout *layout)
{
	Globals global = { 0 };
	Globals stack[MAX_STACK];
	uint32_t stacked = 0;
	// Usages with their page in the high half, as an item of 4 bytes gives them.
	uint32_t usages[MAX_USAGES];
	uint32_t usage_count = 0, usage_min = 0;
	bool ranged = false;
	uint32_t depth = 0, mouse_depth = 0;
	// The next input bit of the report being read. A descriptor that goes back to an earlier report ID isn't one a
	// mouse has; such a report is left out below.
	uint32_t bit = 0;
	HidMouseLayout found = { 0 };

	for (uint32_t at = 0; at < bytes;) {
		const uint8_t prefix = descriptor[at++];
		if (prefix == 0xFE) {
			// A long item: its size, its tag, then its data.
			if (at + 2 > bytes)
				return false;
			at += 2 + descriptor[at];
			continue;
		}
		const uint32_t size = (prefix & 3) == 3 ? 4 : prefix & 3;
		if (size > bytes - at)
			return false;
		const uint32_t value = read_le(descriptor + at, size);
		at += size;
		switch (prefix & 0xFC) {
		case 0x04: global.page = value; break;
		case 0x74: global.size = value > 255 ? 255 : value; break;
		case 0x94: global.count = value; break;
		case 0x84:
			if (found.x.bits && found.y.bits)
				goto done;
			global.id = value;
			bit = 8;
			found = (HidMouseLayout){ .report_id = global.id };
			break;
		case 0xA4:
			if (stacked == MAX_STACK)
				return false;
			stack[stacked++] = global;
			break;
		case 0xB4:
			if (stacked == 0)
				return false;
			global = stack[--stacked];
			break;
		case 0x08:
			if (usage_count < MAX_USAGES)
				usages[usage_count++] = size == 4 ? value : (uint32_t)global.page << 16 | value;
			break;
		case 0x18:
			usage_min = size == 4 ? value : (uint32_t)global.page << 16 | value;
			ranged = true;
			break;
		case 0xA0:
			if (++depth > MAX_DEPTH)
				return false;
			if (value == 1 && mouse_depth == 0 && usage_count && usages[0] == (PAGE_DESKTOP << 16 | USAGE_MOUSE))
				mouse_depth = depth;
			usage_count = 0;
			ranged = false;
			break;
		case 0xC0:
			if (depth == 0)
				return false;
			if (depth == mouse_depth) {
				if (found.x.bits && found.y.bits)
					goto done;
				mouse_depth = 0;
			}
			depth--;
			usage_count = 0;
			ranged = false;
			break;
		case 0x80: {
			// Input: bit 0 constant (padding), bit 1 variable (each field its own usage), bit 2 relative.
			const bool named = mouse_depth && (value & 3) == 2;
			for (uint32_t i = 0; named && i < global.count && i < 256; i++) {
				const uint32_t usage = ranged ? usage_min + i
					: usage_count ? usages[i < usage_count ? i : usage_count - 1] : 0;
				const uint32_t field_bit = bit + i * global.size;
				if (field_bit > 0xFFFF)
					return false;
				const HidField field = { field_bit, global.size };
				if (usage >> 16 == PAGE_BUTTON && global.size == 1) {
					// The first run of buttons, starting at button 1.
					if ((usage & 0xFFFF) == 1 && found.button_count == 0) {
						found.buttons_bit = field_bit;
						found.button_count = 1;
					} else if (found.button_count && (usage & 0xFFFF) == found.button_count + 1u
						&& field_bit == found.buttons_bit + (uint32_t)found.button_count
						&& found.button_count < MAX_BUTTONS) {
						found.button_count++;
					}
				} else if ((value & 4) && global.size && global.size <= MAX_FIELD_BITS) {
					if (usage == (PAGE_DESKTOP << 16 | USAGE_X) && !found.x.bits)
						found.x = field;
					else if (usage == (PAGE_DESKTOP << 16 | USAGE_Y) && !found.y.bits)
						found.y = field;
					else if (usage == (PAGE_DESKTOP << 16 | USAGE_WHEEL) && !found.wheel.bits)
						found.wheel = field;
				}
			}
			bit += (uint32_t)global.size * global.count;
			usage_count = 0;
			ranged = false;
			break;
		}
		case 0x90:
		case 0xB0:
			// Output and feature: fields of other reports, which use up the usages.
			usage_count = 0;
			ranged = false;
			break;
		default: break;
		}
	}
done:
	if (!found.x.bits || !found.y.bits)
		return false;
	*layout = found;
	return true;
}

void hid_boot_layout(HidMouseLayout *layout)
{
	*layout = (HidMouseLayout){
		.button_count = 3,
		.x = { 8, 8 },
		.y = { 16, 8 },
		.wheel = { 24, 8 },
	};
}

static bool read_bits(const uint8_t *report, uint32_t bytes, uint32_t bit, uint32_t bits, uint32_t *value)
{
	*value = 0;
	if (bit + bits > bytes * 8)
		return false;
	for (uint32_t i = 0; i < bits; i++)
		*value |= (uint32_t)(report[(bit + i) / 8] >> (bit + i) % 8 & 1) << i;
	return true;
}

static bool read_signed(const uint8_t *report, uint32_t bytes, HidField field, int16_t *value)
{
	uint32_t raw;
	*value = 0;
	if (!field.bits || !read_bits(report, bytes, field.bit, field.bits, &raw))
		return false;
	const uint32_t sign = 1u << (field.bits - 1);
	*value = (int16_t)(int32_t)((raw ^ sign) - sign);
	return true;
}

bool hid_read_report(const HidMouseLayout *layout, const uint8_t *report, uint32_t bytes, HidMouseReport *mouse)
{
	uint32_t buttons;
	if (layout->report_id && (bytes == 0 || report[0] != layout->report_id))
		return false;
	if (!read_bits(report, bytes, layout->buttons_bit, layout->button_count, &buttons)
		|| !read_signed(report, bytes, layout->x, &mouse->x) || !read_signed(report, bytes, layout->y, &mouse->y))
		return false;
	mouse->buttons = buttons;
	read_signed(report, bytes, layout->wheel, &mouse->wheel);
	return true;
}
