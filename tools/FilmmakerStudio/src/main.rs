//! Slafight Filmmaker Studio: a desktop timeline editor for `FilmmakerScene` cutscenes that drives
//! the live SCP:SL client through the plugin's local Studio bridge and shows the game in a viewport.

mod api;
mod history;
mod model;
mod prefs;
mod selection;
mod ui;
mod viewport;

use gpui_kit::*;
use meow_desktop::desktop::{DesktopApp, Outcome};
use meow_ui::{assets::Chain, layout::window_options, theme};

actions!(filmmaker_studio, [Quit]);

gpui_kit::assets::icon_assets!(
    StudioIcons,
    [
        AppWindow,
        Camera,
        CircleDot,
        Clapperboard,
        CopyPlus,
        Crosshair,
        EyeOff,
        Footprints,
        Grid3x3,
        Lamp,
        Lightbulb,
        Locate,
        Magnet,
        Maximize2,
        MonitorPlay,
        MousePointer2,
        Navigation,
        PanelLeft,
        PersonStanding,
        Pin,
        PinOff,
        Redo2,
        ScanFace,
        Scissors,
        Timer,
        Undo2,
        Video,
        Volume2,
        X,
        ZoomIn,
        ZoomOut
    ]
);

const MARKER: &str = "X-SlafightFilmmakerStudio-Managed=true";

pub const APP: DesktopApp = DesktopApp {
    id: ui::APP_ID,
    name: "Filmmaker Studio",
    generic_name: "Cutscene Editor",
    comment: "Timeline editor for Slafight FilmmakerScene cutscenes with a live SCP:SL viewport",
    categories: "Development;Video;",
    keywords: "scpsl;slafight;cutscene;timeline;camera;",
    icon_png: include_bytes!("../packaging/slafight-filmmaker-studio.png"),
    icon_svg: Some(include_bytes!("../packaging/slafight-filmmaker-studio.svg")),
};

fn main() {
    if std::env::args().nth(1).as_deref() == Some("--register-desktop") {
        let outcome: Outcome = APP.register_current_with_marker(MARKER);
        println!("{outcome:?}");
        return;
    }
    std::thread::spawn(|| APP.register_current_with_marker(MARKER));

    let prefs = prefs::Prefs::load();
    gpui_kit::application()
        .with_assets(Chain(StudioIcons, meow_ui::Assets))
        .run(move |cx| {
            gpui_kit::init(cx);
            theme::load_fonts(cx);
            theme::apply(prefs.theme, None, cx);

            cx.bind_keys([KeyBinding::new("ctrl-q", Quit, None)]);
            cx.on_action(|_: &Quit, cx| cx.quit());
            cx.on_window_closed(|cx, _| {
                if cx.windows().is_empty() {
                    cx.quit();
                }
            })
            .detach();

            let options = window_options(ui::APP_ID, APP.name, 1440., 900., 980., 600., cx);
            let theme_choice = prefs.theme;
            gpui_kit::open_window(options, cx, move |window, cx| {
                theme::apply(theme_choice, Some(window), cx);
                cx.new(|cx| ui::StudioView::new(prefs, window, cx))
            })
            .expect("open window");
            cx.activate(true);
        });
}
