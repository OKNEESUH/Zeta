"""生成 Zeta 的共享品牌图标资源。运行前安装 Pillow。"""

from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
BACKGROUND = '#C96442'
SIZE = 1024


def point(x, y):
    return ((54 + (x - 54) * 1.25) * SIZE / 108,
            (54 + (y - 54) * 1.25) * SIZE / 108)


def curve(start, control_a, control_b, end):
    return [point(*(
        (1 - t) ** 3 * start[axis]
        + 3 * (1 - t) ** 2 * t * control_a[axis]
        + 3 * (1 - t) * t ** 2 * control_b[axis]
        + t ** 3 * end[axis] for axis in (0, 1)))
        for t in (step / 64 for step in range(65))]


icon = Image.new('RGB', (SIZE, SIZE), BACKGROUND)
draw = ImageDraw.Draw(icon)
# 横幅中的白色圆角卡片、棕色书本和白色播放标记。
draw.rounded_rectangle((SIZE * .13, SIZE * .13, SIZE * .87, SIZE * .87),
                       radius=SIZE * .17, fill='#FAF9F6')
for edge, inner, control_a, control_b in ((30, 53, 38, 46), (78, 55, 70, 62)):
    points = curve((edge, 38), (control_a, 35), (control_b, 35), (inner, 40))
    points += curve((inner, 72), (control_b, 67), (control_a, 67), (edge, 70))
    draw.polygon(points, fill=BACKGROUND)
draw.polygon([point(61, 47), point(71, 54), point(61, 61)], fill='#FAF9F6')


def save(path, size):
    path.parent.mkdir(parents=True, exist_ok=True)
    icon.resize((size, size), Image.Resampling.LANCZOS).save(path)


save(ROOT / 'assets/branding/app_icon.png', SIZE)
print('共享品牌图标已生成。')
