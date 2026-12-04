**Configure recording and screenshot file names separately.**
**Prefixes**
Enter up to 64 characters, or leave empty to start with the date/time. Path separators and characters prohibited in Windows file names are not allowed. Select the save folder in the main window.

**Date/time formats**
The millisecond format includes a three-digit millisecond component. Choose the date and time format separately for recordings and screenshots.

**Separator and numbering**
The separator goes between the file name and the number. Leave it blank to attach the number directly. Choose a width of 3 to 6 digits.

- **Append a number only when the file name already exists** · An available name is saved without a number.
- **Use sequential numbering** · Recordings, audio-only files, and screenshots share one counter beginning at the start number. The counter returns to 000000 after 999999. Leading zeros remain visible in the start-number field. The next number is saved in the settings on normal exit. If the number exceeds the selected width, the file name uses its final digits. For example, with a width of three digits, 1001 appears as 001.
- With both options off, each file name uses the first available number starting at 001. Existing files are preserved in every mode.

**Names by capture type**
You can configure a separate prefix, date/time format, separator, and number width for DirectX recording and each screenshot type.
With 'Use the same filename format' checked, DirectX recording inherits 'Recording / audio recording', and each capture type inherits 'Screenshots'. Uncheck it to apply that type's own format. Switching inheritance preserves the individual values you entered.
The extension still follows the selected video, audio or screenshot format; these options change only the file name.

File: output_names.md
