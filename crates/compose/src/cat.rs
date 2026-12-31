//! Decorative ears and tail for the bar. The original glass, clip, hit targets and layout
//! remain unchanged; these two small visuals move with the existing compositor springs.
use crate::{Gfx, Layer, Painter};
use smooth_shapes::color::{rgb, Color, Palette};
use smooth_shapes::{rect, Rect};
use std::rc::Rc;
use windows::core::*;
use windows::UI::Composition::*;

#[derive(Clone, Copy, PartialEq)]
pub(crate) struct CatStyle {
    pub scale: f32,
    pub cute: bool,
    pub flip: bool,
    pub palette: Palette,
    pub solid: bool,
    pub live: bool,
}

pub(crate) struct CatTrim {
    pub root: ContainerVisual,
    pub style: CatStyle,
    _ears: Layer,
    _tail: Layer,
    _ear_mask: Layer,
    _tail_mask: Layer,
    generation: u64,
}

const EAR_SIZE: (f32, f32) = (40.0, 16.0);
const TAIL_SIZE: (f32, f32) = (21.0, 26.0);

impl CatTrim {
    pub fn new(gfx: &Rc<Gfx>, style: CatStyle, props: &CompositionPropertySet, backdrop: Option<&CompositionBrush>) -> Result<Self> {
        let c = &gfx.compositor;
        let root = c.CreateContainerVisual()?;
        let ears = gfx.layer()?;
        let tail = gfx.layer()?;
        let ear_mask = gfx.layer()?;
        let tail_mask = gfx.layer()?;
        let k = style.scale;
        let (ew, eh) = EAR_SIZE;
        let (tw, th) = TAIL_SIZE;
        let place = |v: &SpriteVisual, x: String, y: String| -> Result<()> {
            let expr = c.CreateExpressionAnimationWithExpression(&HSTRING::from(format!("Vector3(g.px - g.w * g.ax + ({x}), g.py - g.h * g.ay + ({y}), 0)")))?;
            expr.SetReferenceParameter(h!("g"), props)?;
            v.StartAnimation(h!("Offset"), &expr)
        };
        let ex = format!("g.w / 2 - {}", ew * k / 2.0);
        let ey = format!("-{}", 4.0 * k);
        let tx = if style.flip { format!("-{}", 7.0 * k) } else { format!("g.w - {}", (tw - 7.0) * k) };
        let ty = format!("g.h - {}", th * k);
        let p = style.palette;
        let fill = if style.solid { p.solid } else { p.tint.0 };
        let lower = if style.solid { p.solid } else { p.tint.1 };
        let rim = p.rim.0;
        ears.paint(ew, eh, k, |p| draw_ears(p, fill, rim, style.cute))?;
        tail.paint(tw, th, k, |p| draw_tail(p, lower, rim, style.flip, style.cute))?;
        // The mask is optional: on live glass, use the same host backdrop as the body.
        // If the compositor does not support a backdrop as a mask source, the tinted
        // translucent trim remains visible instead.
        if let Some(backdrop) = backdrop.filter(|_| style.live) {
            let transparent = Color::WHITE.alpha(0.0);
            ear_mask.paint(ew, eh, k, |p| draw_ears(p, Color::WHITE, transparent, false))?;
            tail_mask.paint(tw, th, k, |p| draw_tail(p, Color::WHITE, transparent, style.flip, false))?;
            for (layer, x, y) in [(&ear_mask, &ex, &ey), (&tail_mask, &tx, &ty)] {
                let attach = || -> Result<()> {
                    let mask = c.CreateMaskBrush()?;
                    mask.SetMask(layer.brush())?;
                    mask.SetSource(backdrop)?;
                    layer.visual.SetBrush(&mask)?;
                    place(&layer.visual, x.to_string(), y.to_string())?;
                    root.Children()?.InsertAtTop(&layer.visual)
                };
                let _ = attach();
            }
        }
        place(&ears.visual, ex, ey)?;
        place(&tail.visual, tx, ty)?;
        root.Children()?.InsertAtTop(&ears.visual)?;
        root.Children()?.InsertAtTop(&tail.visual)?;
        // No clipping or hit-test changes; these are only decorative visuals.
        Ok(Self { root, style, _ears: ears, _tail: tail, _ear_mask: ear_mask, _tail_mask: tail_mask, generation: gfx.generation() })
    }

    pub fn stale(&self, gfx: &Gfx) -> bool {
        // Keep the drawing surfaces alive with their visuals, and rebuild after device loss.
        self.generation != gfx.generation()
    }
}

fn draw_ears(p: &Painter, fill: Color, rim: Color, cute: bool) {
    for right in [false, true] {
        let point = |(x, y)| if right { (40.0 - x, y) } else { (x, y) };
        let shape = [
            [(3.6, 8.0), (3.0, 2.0), (5.3, 0.8)],
            [(7.2, 0.1), (13.1, 4.2), (17.0, 6.8)],
            [(15.2, 10.8), (9.4, 13.6), (5.6, 13.7)],
        ].map(|seg| seg.map(point));
        p.cat_outline(point((5.6, 13.7)), &shape, fill, rim);
        if cute {
            let inset = [
                [(6.1, 7.2), (5.5, 3.9), (6.5, 3.3)],
                [(7.5, 3.2), (11.5, 6.0), (13.0, 7.9)],
                [(11.2, 9.7), (8.5, 11.0), (7.2, 11.2)],
            ].map(|seg| seg.map(point));
            p.cat_outline(point((7.2, 11.2)), &inset, rgb(0xf4b3c5).alpha(0.68), Color::WHITE.alpha(0.24));
        }
    }
    if cute {
        // One tiny bow, entirely within the ear decoration.
        let bow = rgb(0xa4b6a4).alpha(0.92);
        p.cat_outline((31.0, 4.5), &[[(26.8, 0.6), (24.0, 3.0), (25.0, 5.4)], [(25.7, 7.3), (28.5, 6.6), (31.0, 4.5)]], bow, rim);
        p.cat_outline((31.0, 4.5), &[[(35.2, 0.6), (38.0, 3.0), (37.0, 5.4)], [(36.3, 7.3), (33.5, 6.6), (31.0, 4.5)]], bow, rim);
        p.circle(31.0, 4.5, 1.25, bow);
    }
}

fn draw_tail(p: &Painter, fill: Color, rim: Color, flip: bool, cute: bool) {
    let point = |(x, y)| if flip { (21.0 - x, y) } else { (x, y) };
    let shape = [
        [(8.0, 25.8), (17.5, 21.7), (18.5, 10.0)],
        [(19.0, 7.0), (20.5, 3.2), (17.5, 2.7)],
        [(14.7, 2.0), (14.0, 5.5), (13.9, 9.2)],
        [(13.4, 16.0), (9.2, 19.9), (2.0, 20.2)],
        [(0.6, 21.0), (0.6, 23.0), (2.0, 23.9)],
    ].map(|seg| seg.map(point));
    p.cat_outline(point((2.0, 23.9)), &shape, fill, rim);
    if cute {
        // A little paw print on the curl, away from the clock and all button content.
        let pink = rgb(0xf4b3c5).alpha(0.9);
        for (x, y, r) in [(16.1, 6.2, 0.48), (17.1, 5.3, 0.48), (18.2, 5.6, 0.48), (17.1, 7.1, 0.8)] {
            let (x, y) = point((x, y));
            p.circle(x, y, r, pink);
        }
    }
}

/// Match the live ornaments in Smooth's built-in offscreen bar preview.
pub fn cat_preview(p: &mut Painter, r: Rect, palette: &Palette, cute: bool, flip: bool) {
    let (ew, eh) = EAR_SIZE;
    let (tw, th) = TAIL_SIZE;
    p.inner(rect(r.cx() - ew / 2.0, r.y - 4.0, ew, eh),
        |p| draw_ears(p, palette.tint.0, palette.rim.0, cute));
    let x = if flip { r.x - 7.0 } else { r.right() - tw + 7.0 };
    p.inner(rect(x, r.bottom() - th, tw, th),
        |p| draw_tail(p, palette.tint.1, palette.rim.0, flip, cute));
}

