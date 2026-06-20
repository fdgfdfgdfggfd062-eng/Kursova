// attachmentMenu.js

export function initAttachmentMenu(onUploadSuccess, getAuthToken, getServerUrl) {
    const btnAttach = document.getElementById('btn-attach');
    const menu = document.getElementById('attachment-menu');
    const fileInput = document.getElementById('hidden-file-input');

    if (!btnAttach || !menu || !fileInput) return;

    // 1. Открытие/закрытие меню по клику на скрепку
    btnAttach.onclick = (e) => {
        e.stopPropagation(); // Чтобы клик не ушел дальше и не закрыл меню сразу
        menu.classList.toggle('active');
    };

    // 2. Закрытие меню при клике в любое другое место
    document.addEventListener('click', (e) => {
        if (!menu.contains(e.target) && e.target !== btnAttach) {
            menu.classList.remove('active');
        }
    });

    // 3. Нажатие на "Фото або відео"
    document.getElementById('attach-photo').onclick = () => {
        fileInput.accept = "image/*,video/*";
        fileInput.click();
        menu.classList.remove('active');
    };

    // 4. Нажатие на "Документ"
    document.getElementById('attach-doc').onclick = () => {
        fileInput.accept = "*"; // Разрешаем любые файлы
        fileInput.click();
        menu.classList.remove('active');
    };

    // 5. Заглушки на будущее
    document.getElementById('attach-contact').onclick = () => {
        alert("Функція 'Контакт' буде додана у наступних оновленнях!");
        menu.classList.remove('active');
    };
    document.getElementById('attach-poll').onclick = () => {
        alert("Функція 'Опитування' буде додана у наступних оновленнях!");
        menu.classList.remove('active');
    };

    // 6. МАГИЯ ЗАГРУЗКИ ФАЙЛА НА СЕРВЕР
    fileInput.onchange = async (e) => {
        const file = e.target.files[0];
        if (!file) return;

        fileInput.value = ''; // Сбрасываем инпут, чтобы можно было выбрать тот же файл снова

        // Собираем данные для отправки
        const formData = new FormData();
        formData.append("file", file);

        try {
            // Меняем иконку скрепки на "часики" (типа грузим) - по желанию, пока просто логируем
            console.log("Завантаження файлу: ", file.name);

            const res = await fetch(`${getServerUrl()}/upload`, {
                method: 'POST',
                headers: {
                    'Authorization': `Bearer ${getAuthToken()}`
                },
                body: formData
            });

            if (!res.ok) {
                const err = await res.json();
                throw new Error(err.message || "Помилка завантаження файлу");
            }

            const data = await res.json();
            // Файл загружен! Отдаем ссылку обратно в main.js
            onUploadSuccess(data.url); 

        } catch (err) {
            alert("Помилка: " + err.message);
        }
    };
}