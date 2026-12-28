FROM python:3.12-slim
WORKDIR /app
RUN pip install --no-cache-dir websockets
COPY server.py .
EXPOSE 29350
CMD ["python", "server.py", "--host", "0.0.0.0", "--port", "29350"]
