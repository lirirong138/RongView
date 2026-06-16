from __future__ import annotations

import math
import os
import sys
import tkinter as tk
from pathlib import Path
from tkinter import filedialog, messagebox, ttk

from PIL import Image, ImageOps, ImageTk, UnidentifiedImageError

APP_NAME = "ImageViwer"
SUPPORTED_EXTENSIONS = {
    ".bmp",
    ".dib",
    ".gif",
    ".ico",
    ".jfif",
    ".jpeg",
    ".jpg",
    ".pbm",
    ".pgm",
    ".png",
    ".ppm",
    ".tif",
    ".tiff",
    ".webp",
}


class ImageViewer(tk.Tk):
    def __init__(self) -> None:
        super().__init__()
        self.title(APP_NAME)
        self.geometry("1180x760")
        self.minsize(760, 480)
        self.configure(bg="#17191f")

        self.images: list[Path] = []
        self.current_index = -1
        self.original_image: Image.Image | None = None
        self.rendered_image: ImageTk.PhotoImage | None = None
        self.zoom = 1.0
        self.rotation = 0
        self.fit_to_window = True
        self.fullscreen = False
        self.slideshow_running = False
        self.slideshow_delay_ms = 3000
        self.drag_start: tuple[int, int] | None = None

        self._build_styles()
        self._build_ui()
        self._bind_shortcuts()

        if len(sys.argv) > 1:
            self.open_path(Path(sys.argv[1]))

    def _build_styles(self) -> None:
        style = ttk.Style(self)
        style.theme_use("clam")
        style.configure("Root.TFrame", background="#17191f")
        style.configure("Panel.TFrame", background="#20232b")
        style.configure("Toolbar.TFrame", background="#20232b")
        style.configure("Status.TLabel", background="#20232b", foreground="#d9deea")
        style.configure("Muted.TLabel", background="#20232b", foreground="#8791a3")
        style.configure("Tool.TButton", padding=(10, 5), font=("Segoe UI", 10))
        style.configure("Accent.TButton", padding=(10, 5), font=("Segoe UI", 10, "bold"))

    def _build_ui(self) -> None:
        self.columnconfigure(1, weight=1)
        self.rowconfigure(1, weight=1)

        toolbar = ttk.Frame(self, style="Toolbar.TFrame")
        toolbar.grid(row=0, column=0, columnspan=2, sticky="ew")

        controls = [
            ("Open", self.choose_image, "Ctrl+O"),
            ("Folder", self.choose_folder, "Ctrl+Shift+O"),
            ("Prev", self.previous_image, "Left"),
            ("Next", self.next_image, "Right"),
            ("Fit", self.fit_image, "Ctrl+0"),
            ("100%", self.actual_size, "Ctrl+1"),
            ("-", self.zoom_out, "-"),
            ("+", self.zoom_in, "+"),
            ("Left", self.rotate_left, "["),
            ("Right", self.rotate_right, "]"),
            ("Play", self.toggle_slideshow, "Space"),
            ("Full", self.toggle_fullscreen, "F11"),
        ]
        for text, command, tip in controls:
            button = ttk.Button(toolbar, text=text, command=command, style="Tool.TButton")
            button.pack(side="left", padx=(8 if text == "Open" else 2, 2), pady=8)
            self._tooltip(button, tip)

        ttk.Button(toolbar, text="Copy path", command=self.copy_path, style="Tool.TButton").pack(
            side="right", padx=8, pady=8
        )

        sidebar = ttk.Frame(self, style="Panel.TFrame", width=260)
        sidebar.grid(row=1, column=0, sticky="nsw")
        sidebar.grid_propagate(False)
        sidebar.rowconfigure(1, weight=1)

        self.folder_label = ttk.Label(
            sidebar,
            text="No folder loaded",
            style="Muted.TLabel",
            anchor="w",
            padding=(12, 10),
        )
        self.folder_label.grid(row=0, column=0, sticky="ew")

        list_frame = ttk.Frame(sidebar, style="Panel.TFrame")
        list_frame.grid(row=1, column=0, sticky="nsew", padx=10)
        list_frame.rowconfigure(0, weight=1)
        list_frame.columnconfigure(0, weight=1)

        self.file_list = tk.Listbox(
            list_frame,
            activestyle="none",
            bg="#181b22",
            fg="#dce3f1",
            selectbackground="#3c6df0",
            selectforeground="#ffffff",
            highlightthickness=0,
            borderwidth=0,
            font=("Segoe UI", 10),
        )
        self.file_list.grid(row=0, column=0, sticky="nsew")
        self.file_list.bind("<<ListboxSelect>>", self._on_file_selected)

        scrollbar = ttk.Scrollbar(list_frame, orient="vertical", command=self.file_list.yview)
        scrollbar.grid(row=0, column=1, sticky="ns")
        self.file_list.configure(yscrollcommand=scrollbar.set)

        self.info_label = ttk.Label(
            sidebar,
            text="Open an image to begin",
            style="Muted.TLabel",
            justify="left",
            padding=(12, 10),
        )
        self.info_label.grid(row=2, column=0, sticky="ew")

        self.canvas = tk.Canvas(
            self,
            bg="#111318",
            highlightthickness=0,
            cursor="fleur",
        )
        self.canvas.grid(row=1, column=1, sticky="nsew")
        self.canvas.bind("<Configure>", self._on_canvas_resized)
        self.canvas.bind("<ButtonPress-1>", self._start_pan)
        self.canvas.bind("<B1-Motion>", self._pan)
        self.canvas.bind("<MouseWheel>", self._mousewheel_zoom)

        status = ttk.Frame(self, style="Toolbar.TFrame")
        status.grid(row=2, column=0, columnspan=2, sticky="ew")
        self.status_label = ttk.Label(status, text="Ready", style="Status.TLabel", padding=(10, 6))
        self.status_label.pack(side="left")

    def _bind_shortcuts(self) -> None:
        self.bind("<Control-o>", lambda _event: self.choose_image())
        self.bind("<Control-Shift-O>", lambda _event: self.choose_folder())
        self.bind("<Left>", lambda _event: self.previous_image())
        self.bind("<Right>", lambda _event: self.next_image())
        self.bind("<Home>", lambda _event: self.show_image(0))
        self.bind("<End>", lambda _event: self.show_image(len(self.images) - 1))
        self.bind("<plus>", lambda _event: self.zoom_in())
        self.bind("<KP_Add>", lambda _event: self.zoom_in())
        self.bind("<minus>", lambda _event: self.zoom_out())
        self.bind("<KP_Subtract>", lambda _event: self.zoom_out())
        self.bind("<Control-0>", lambda _event: self.fit_image())
        self.bind("<Control-1>", lambda _event: self.actual_size())
        self.bind("<bracketleft>", lambda _event: self.rotate_left())
        self.bind("<bracketright>", lambda _event: self.rotate_right())
        self.bind("<space>", lambda _event: self.toggle_slideshow())
        self.bind("<F11>", lambda _event: self.toggle_fullscreen())
        self.bind("<Delete>", lambda _event: self.delete_current_image())
        self.bind("<Escape>", lambda _event: self.escape())

    def _tooltip(self, widget: tk.Widget, text: str) -> None:
        tip: tk.Toplevel | None = None

        def show(_event: tk.Event) -> None:
            nonlocal tip
            if tip is not None:
                return
            x = widget.winfo_rootx() + 8
            y = widget.winfo_rooty() + widget.winfo_height() + 4
            tip = tk.Toplevel(widget)
            tip.wm_overrideredirect(True)
            tip.wm_geometry(f"+{x}+{y}")
            label = tk.Label(
                tip,
                text=text,
                bg="#272b35",
                fg="#eef3ff",
                padx=7,
                pady=3,
                font=("Segoe UI", 9),
            )
            label.pack()

        def hide(_event: tk.Event) -> None:
            nonlocal tip
            if tip is not None:
                tip.destroy()
                tip = None

        widget.bind("<Enter>", show)
        widget.bind("<Leave>", hide)

    def choose_image(self) -> None:
        path = filedialog.askopenfilename(
            title="Open image",
            filetypes=[
                ("Image files", "*.jpg *.jpeg *.png *.gif *.bmp *.webp *.tif *.tiff *.ico"),
                ("All files", "*.*"),
            ],
        )
        if path:
            self.open_path(Path(path))

    def choose_folder(self) -> None:
        folder = filedialog.askdirectory(title="Open folder")
        if folder:
            self.load_folder(Path(folder))

    def open_path(self, path: Path) -> None:
        path = path.expanduser().resolve()
        if path.is_dir():
            self.load_folder(path)
            return
        if not self._is_image(path):
            messagebox.showerror(APP_NAME, f"Unsupported image type:\n{path}")
            return
        self.load_folder(path.parent, selected=path)

    def load_folder(self, folder: Path, selected: Path | None = None) -> None:
        files = sorted(
            [item for item in folder.iterdir() if item.is_file() and self._is_image(item)],
            key=lambda item: item.name.lower(),
        )
        if not files:
            messagebox.showinfo(APP_NAME, "No supported images were found in this folder.")
            return

        self.images = files
        self.file_list.delete(0, tk.END)
        for image_path in self.images:
            self.file_list.insert(tk.END, image_path.name)

        self.folder_label.configure(text=str(folder))
        index = self.images.index(selected) if selected in self.images else 0
        self.show_image(index)

    def show_image(self, index: int) -> None:
        if not self.images or index < 0 or index >= len(self.images):
            return
        path = self.images[index]
        try:
            with Image.open(path) as image:
                self.original_image = ImageOps.exif_transpose(image).convert("RGBA")
        except (OSError, UnidentifiedImageError) as exc:
            messagebox.showerror(APP_NAME, f"Could not open image:\n{path}\n\n{exc}")
            return

        self.current_index = index
        self.rotation = 0
        self.fit_to_window = True
        self._sync_list_selection()
        self._render_image(center=True)
        self._update_window_title()
        self._update_info()

    def _render_image(self, center: bool = False) -> None:
        if self.original_image is None:
            return

        image = self.original_image.rotate(self.rotation, expand=True)
        canvas_width = max(self.canvas.winfo_width(), 1)
        canvas_height = max(self.canvas.winfo_height(), 1)

        if self.fit_to_window:
            width_ratio = canvas_width / max(image.width, 1)
            height_ratio = canvas_height / max(image.height, 1)
            self.zoom = min(width_ratio, height_ratio, 1.0)

        scaled_width = max(1, int(image.width * self.zoom))
        scaled_height = max(1, int(image.height * self.zoom))
        resampling = Image.Resampling.LANCZOS if self.zoom < 1 else Image.Resampling.BICUBIC
        image = image.resize((scaled_width, scaled_height), resampling)
        self.rendered_image = ImageTk.PhotoImage(image)

        if center or not self.canvas.find_withtag("main_image"):
            x = canvas_width // 2
            y = canvas_height // 2
        else:
            coords = self.canvas.coords("main_image")
            x = coords[0] if coords else canvas_width // 2
            y = coords[1] if coords else canvas_height // 2

        self.canvas.delete("main_image")
        self.canvas.create_image(x, y, image=self.rendered_image, tags=("main_image",), anchor="center")
        self.canvas.configure(scrollregion=self.canvas.bbox("all"))
        self._update_status()

    def _on_canvas_resized(self, _event: tk.Event) -> None:
        if self.fit_to_window:
            self._render_image(center=True)

    def _start_pan(self, event: tk.Event) -> None:
        self.drag_start = (event.x, event.y)

    def _pan(self, event: tk.Event) -> None:
        if self.drag_start is None:
            return
        dx = event.x - self.drag_start[0]
        dy = event.y - self.drag_start[1]
        self.canvas.move("main_image", dx, dy)
        self.drag_start = (event.x, event.y)

    def _mousewheel_zoom(self, event: tk.Event) -> None:
        if event.delta > 0:
            self.zoom_in()
        else:
            self.zoom_out()

    def zoom_in(self) -> None:
        self._set_zoom(self.zoom * 1.15)

    def zoom_out(self) -> None:
        self._set_zoom(self.zoom / 1.15)

    def _set_zoom(self, value: float) -> None:
        self.fit_to_window = False
        self.zoom = max(0.05, min(value, 12.0))
        self._render_image()

    def fit_image(self) -> None:
        self.fit_to_window = True
        self._render_image(center=True)

    def actual_size(self) -> None:
        self.fit_to_window = False
        self.zoom = 1.0
        self._render_image(center=True)

    def rotate_left(self) -> None:
        self.rotation = (self.rotation + 90) % 360
        self._render_image(center=True)

    def rotate_right(self) -> None:
        self.rotation = (self.rotation - 90) % 360
        self._render_image(center=True)

    def previous_image(self) -> None:
        if self.images:
            self.show_image((self.current_index - 1) % len(self.images))

    def next_image(self) -> None:
        if self.images:
            self.show_image((self.current_index + 1) % len(self.images))

    def toggle_slideshow(self) -> None:
        self.slideshow_running = not self.slideshow_running
        if self.slideshow_running:
            self._update_status("Slideshow running")
            self.after(self.slideshow_delay_ms, self._slideshow_tick)
        else:
            self._update_status("Slideshow stopped")

    def _slideshow_tick(self) -> None:
        if not self.slideshow_running:
            return
        self.next_image()
        self.after(self.slideshow_delay_ms, self._slideshow_tick)

    def toggle_fullscreen(self) -> None:
        self.fullscreen = not self.fullscreen
        self.attributes("-fullscreen", self.fullscreen)

    def escape(self) -> None:
        if self.fullscreen:
            self.fullscreen = False
            self.attributes("-fullscreen", False)
        else:
            self.destroy()

    def copy_path(self) -> None:
        path = self.current_path
        if path is None:
            return
        self.clipboard_clear()
        self.clipboard_append(str(path))
        self._update_status("Path copied")

    def delete_current_image(self) -> None:
        path = self.current_path
        if path is None:
            return
        if not messagebox.askyesno(APP_NAME, f"Delete this image?\n\n{path.name}"):
            return

        try:
            try:
                from send2trash import send2trash

                send2trash(str(path))
            except ImportError:
                path.unlink()
        except OSError as exc:
            messagebox.showerror(APP_NAME, f"Could not delete image:\n{exc}")
            return

        removed_index = self.current_index
        del self.images[removed_index]
        self.file_list.delete(removed_index)
        self.original_image = None
        self.canvas.delete("all")
        if self.images:
            self.show_image(min(removed_index, len(self.images) - 1))
        else:
            self.current_index = -1
            self.info_label.configure(text="No images left")
            self._update_status("No images left")

    def _on_file_selected(self, _event: tk.Event) -> None:
        selection = self.file_list.curselection()
        if selection and selection[0] != self.current_index:
            self.show_image(selection[0])

    def _sync_list_selection(self) -> None:
        self.file_list.selection_clear(0, tk.END)
        self.file_list.selection_set(self.current_index)
        self.file_list.activate(self.current_index)
        self.file_list.see(self.current_index)

    def _update_window_title(self) -> None:
        path = self.current_path
        name = path.name if path else APP_NAME
        self.title(f"{name} - {APP_NAME}")

    def _update_info(self) -> None:
        path = self.current_path
        if path is None or self.original_image is None:
            return
        size_mb = path.stat().st_size / (1024 * 1024)
        self.info_label.configure(
            text=(
                f"{self.current_index + 1} / {len(self.images)}\n"
                f"{self.original_image.width} x {self.original_image.height}px\n"
                f"{size_mb:.2f} MB"
            )
        )

    def _update_status(self, message: str | None = None) -> None:
        if message is None:
            path = self.current_path
            zoom_percent = math.floor(self.zoom * 100)
            message = f"{path.name if path else 'Ready'}  |  {zoom_percent}%"
        self.status_label.configure(text=message)

    @property
    def current_path(self) -> Path | None:
        if 0 <= self.current_index < len(self.images):
            return self.images[self.current_index]
        return None

    @staticmethod
    def _is_image(path: Path) -> bool:
        return path.suffix.lower() in SUPPORTED_EXTENSIONS


def main() -> None:
    app = ImageViewer()
    app.mainloop()


if __name__ == "__main__":
    main()
