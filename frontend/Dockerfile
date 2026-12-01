FROM node:22-alpine
WORKDIR /app
COPY frontend/package.json .
RUN npm install --no-audit --no-fund
COPY frontend/ .
EXPOSE 5173
CMD ["npx", "vite", "--host", "0.0.0.0", "--port", "5173"]
