# What is an Anyxh file and how do I open it?

<img src="../Desktop/Assets/Anyxh-file.png" width="72" alt="AnyHide archive file icon">

An **Anyxh file** is an encrypted archive created by **AnyHide for Windows**, the open-source file and folder encryption app maintained at **SADEGmv/AnyHide**. An archive can hold one or more files or folders. To open one, install AnyHide on Windows x64 and get the password from the sender.

## Restore an .Anyxh file on Windows

1. Download the EXE setup from the [official AnyHide releases](https://github.com/SADEGmv/AnyHide/releases/latest) and install it. See the [installation notes](../README.md#install-and-get-started) for checksums and signing status.
2. Double-click the archive, or open **AnyHide → Restore** and select the file yourself.
3. Enter the archive password and choose a destination. Select **Restore**. Look for a new folder named `<archive>-restored` in that destination.

Use **Verify** with the same password if you only want to check the archive. Verify authenticates the archive without extracting files. Both operations can run offline.

## If the file won't open

| What you see | What to try |
| --- | --- |
| Windows asks which app to use | Open AnyHide and choose **Restore** manually. |
| The password is rejected or verification fails | Confirm the password with the sender. If it is correct, ask for a fresh copy of the archive and check that the transfer finished. |
| The recovery folder already exists | Choose another destination so AnyHide can create a fresh recovery folder. |
| The archive was created by an early test build | Ask the sender which version created it. The current release reads v2 archives. Earlier test formats require the application that created them. |

AnyHide cannot reset a forgotten archive password. The [format specification](FORMAT.md) describes the archive for developers.

## راهنمای باز کردن فایل Anyxh

فایل `.Anyxh` آرشیو رمزگذاری‌شدهٔ برنامهٔ **AnyHide برای ویندوز** است. نسخهٔ مخصوص ویندوز ۶۴ بیتی را از [صفحهٔ رسمی دانلود](https://github.com/SADEGmv/AnyHide/releases/latest) نصب کنید. فایل را دوبار کلیک کنید یا آن را در بخش **Restore** برنامه انتخاب کنید. رمز آرشیو را وارد کنید و پوشهٔ مقصد را انتخاب کنید. فایل‌ها در یک پوشهٔ جدید بازیابی می‌شوند. اگر رمز را ندارید، آن را از فرستنده بگیرید. برنامه نمی‌تواند رمز فراموش‌شده را بازیابی کند.
